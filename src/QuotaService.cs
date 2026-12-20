using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AntigravitySwitcher
{
    internal static class QuotaService
    {
        private static int _quotaSwapDepth;
        private static long _lastQuotaSwapDefaultStorageTicks;

        public static bool IsQuotaSwapInProgress
        {
            get { return Interlocked.CompareExchange(ref _quotaSwapDepth, 0, 0) > 0; }
        }

        public static DateTime LastQuotaSwapDefaultStorageWriteUtc
        {
            get
            {
                long ticks = Interlocked.Read(ref _lastQuotaSwapDefaultStorageTicks);
                return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.MinValue;
            }
            internal set
            {
                Interlocked.Exchange(ref _lastQuotaSwapDefaultStorageTicks, value == DateTime.MinValue ? 0 : value.ToUniversalTime().Ticks);
            }
        }

        private static DateTime GetDefaultAppStorageWriteTimeUtc()
        {
            try
            {
                string path = Path.Combine(ProfileStore.GetDefaultAntigravityDataDir(), "app_storage.json");
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        public static string FindAgyCli()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                string standard = Path.Combine(localAppData, "agy", "bin", "agy.exe");
                if (File.Exists(standard)) return standard;
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(Path.PathSeparator))
            {
                string dir = entry.Trim().Trim('"');
                if (dir.Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(dir, "agy.exe");
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
                catch
                {
                }
            }

            return null;
        }

        public static QuotaSnapshot FetchActiveQuotaAndModels(out string errorMessage)
        {
            errorMessage = null;
            string agyExe = FindAgyCli();
            if (string.IsNullOrEmpty(agyExe))
            {
                errorMessage = I18n.T(
                    "ابزار رسمی agy.exe پیدا نشد (مسیر پیش‌فرض: %LOCALAPPDATA%\\agy\\bin\\agy.exe).",
                    "Official agy.exe CLI was not found (expected at %LOCALAPPDATA%\\agy\\bin\\agy.exe)."
                );
                return null;
            }

            string usageOut;
            string usageErr;
            int usageExit = RunProcess(agyExe, "usage --json", 15000, out usageOut, out usageErr);
            if (usageExit != 0 || string.IsNullOrWhiteSpace(usageOut))
            {
                string detail = TruncateDetail(usageErr);
                errorMessage = I18n.T(
                    "خواندن سهمیه از agy usage --json ناموفق بود (کد خروج: " + usageExit + ")" + (detail.Length > 0 ? ": " + detail : "."),
                    "Failed to read quota from agy usage --json (exit code: " + usageExit + ")" + (detail.Length > 0 ? ": " + detail : ".")
                );
                return null;
            }

            var snapshot = new QuotaSnapshot
            {
                UpdatedAt = DateTime.UtcNow.ToString("o")
            };

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                var root = serializer.DeserializeObject(usageOut) as Dictionary<string, object>;
                if (root == null)
                {
                    errorMessage = I18n.T("ساختار JSON دریافتی از agy usage معتبر نیست.", "Invalid JSON received from agy usage.");
                    return null;
                }

                string status = GetString(root, "status");
                if (!string.Equals(status, "SUCCESS", StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = I18n.T("وضعیت سهمیه ناموفق بود: ", "Quota status failed: ") + (status ?? I18n.T("نامشخص", "Unknown"));
                    return null;
                }

                var command = GetDict(root, "command");
                var data = GetDict(command, "data");
                var groupsObj = GetList(data, "groups");
                if (groupsObj != null)
                {
                    foreach (object gObj in groupsObj)
                    {
                        var gDict = gObj as Dictionary<string, object>;
                        if (gDict == null) continue;

                        var group = new QuotaGroup
                        {
                            Name = GetString(gDict, "name"),
                            Description = GetString(gDict, "description")
                        };

                        var bucketsObj = GetList(gDict, "buckets");
                        if (bucketsObj != null)
                        {
                            foreach (object bObj in bucketsObj)
                            {
                                var bDict = bObj as Dictionary<string, object>;
                                if (bDict == null) continue;
                                group.Buckets.Add(new QuotaBucket
                                {
                                    Id = GetString(bDict, "id"),
                                    Name = GetString(bDict, "name"),
                                    Window = GetString(bDict, "window"),
                                    RemainingFraction = GetDouble(bDict, "remaining_fraction", -1),
                                    ResetTime = GetString(bDict, "reset_time")
                                });
                            }
                        }

                        snapshot.Groups.Add(group);
                    }
                }
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("خطا در پردازش خروجی agy usage: ", "Failed to parse agy usage output: ") + ex.Message;
                return null;
            }

            // Fetch available models (best-effort; do not fail whole sync if models list errors)
            string modelsOut;
            string modelsErr;
            int modelsExit = RunProcess(agyExe, "models", 15000, out modelsOut, out modelsErr);
            if (modelsExit == 0 && !string.IsNullOrWhiteSpace(modelsOut))
            {
                foreach (string rawLine in modelsOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("Fetching ", StringComparison.OrdinalIgnoreCase)) continue;
                    string[] parts = line.Split('\t');
                    string display = parts.Length >= 2 ? parts[1].Trim() : parts[0].Trim();
                    string baseName = StripEffortLevel(display);
                    if (baseName.Length > 0 && !ContainsIgnoreCase(snapshot.AvailableModels, baseName))
                    {
                        snapshot.AvailableModels.Add(baseName);
                    }
                }
            }

            return snapshot;
        }

        /// <summary>
        /// Safely refreshes quota &amp; available models for a specific profile (active or inactive).
        /// For inactive profiles, temporarily swaps ONLY the two Antigravity Credential Manager entries
        /// under switcher.agylock and ALWAYS restores the active profile's live credentials in finally.
        /// Never logs, prints, or stores any token or secret.
        /// </summary>
        public static QuotaSnapshot FetchQuotaForProfile(
            ProfileStore store,
            SwitcherConfig config,
            ProfileItem target,
            out string errorMessage)
        {
            string activeId = config != null ? config.ActiveProfileId : "";
            string targetId = target != null ? target.Id : "";
            return FetchQuotaForProfile(store, activeId, targetId, out errorMessage);
        }

        public static QuotaSnapshot FetchQuotaForProfile(
            ProfileStore store,
            string activeProfileId,
            string targetId,
            out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(targetId))
            {
                errorMessage = I18n.T("پروفایل انتخاب‌شده نامعتبر است.", "Invalid profile.");
                return null;
            }

            bool isActive = string.Equals(targetId, activeProfileId, StringComparison.OrdinalIgnoreCase);
            if (isActive)
            {
                return FetchActiveQuotaAndModels(out errorMessage);
            }

            string safeTargetId = ProfileStore.SanitizeProfileId(targetId);
            string targetVaultDir = Path.Combine(store.ProfilesDir, safeTargetId);
            if (!CredentialVault.HasSavedVault(targetVaultDir))
            {
                errorMessage = I18n.T(
                    "این اکانت هنوز نشست ذخیره‌شده ندارد. ابتدا یک بار روی آن سوییچ و وارد شوید.",
                    "This account has no saved session yet. Switch to it and sign in once first."
                );
                return null;
            }

            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 8000))
            {
                if (lockHandle == null)
                {
                    errorMessage = I18n.T(
                        "یک عملیات دیگر در حال انجام است. چند ثانیه بعد دوباره تلاش کنید.",
                        "Another operation is currently in progress. Please try again in a few seconds."
                    );
                    return null;
                }

                List<CredentialEntry> liveSnapshot = null;
                List<CredentialEntry> targetCreds = null;
                bool swapped = false;
                DateTime defaultStorageBeforeUtc = GetDefaultAppStorageWriteTimeUtc();
                Interlocked.Increment(ref _quotaSwapDepth);

                try
                {
                    liveSnapshot = CredentialVault.ReadLiveCredentials();
                    bool recovered;
                    targetCreds = CredentialVault.LoadVault(targetVaultDir, out recovered);
                    if (targetCreds == null || targetCreds.Count == 0)
                    {
                        errorMessage = I18n.T("نشست ذخیره‌شدهٔ این اکانت خالی است.", "Saved session for this account is empty.");
                        return null;
                    }

                    CredentialVault.ApplyLiveCredentials(targetCreds);
                    swapped = true;
                    Program.LogStep("QuotaSwap START target=" + safeTargetId);

                    return FetchActiveQuotaAndModels(out errorMessage);
                }
                catch (Exception ex)
                {
                    errorMessage = I18n.T("خطا در خواندن سهمیهٔ این اکانت: ", "Failed to read quota for this account: ") + ex.Message;
                    return null;
                }
                finally
                {
                    DateTime defaultStorageAfterUtc = GetDefaultAppStorageWriteTimeUtc();
                    if (defaultStorageAfterUtc != DateTime.MinValue && defaultStorageAfterUtc != defaultStorageBeforeUtc)
                    {
                        LastQuotaSwapDefaultStorageWriteUtc = defaultStorageAfterUtc;
                    }
                    if (swapped && liveSnapshot != null)
                    {
                        try
                        {
                            CredentialVault.ApplyLiveCredentials(liveSnapshot);
                            Program.LogStep("QuotaSwap RESTORED target=" + safeTargetId);
                        }
                        catch
                        {
                            Program.LogStep("QuotaSwap RESTORE FAILED target=" + safeTargetId);
                        }
                    }
                    CredentialVault.ClearEntriesInMemory(liveSnapshot);
                    CredentialVault.ClearEntriesInMemory(targetCreds);
                    Interlocked.Decrement(ref _quotaSwapDepth);
                }
            }
        }

        private static readonly Regex EffortSuffixRegex = new Regex(
            @"\s*\(\s*(high|xhigh|medium|low|extra|max|minimal|none|thinking)\s*\)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled
        );

        public static string StripEffortLevel(string modelName)
        {
            if (string.IsNullOrWhiteSpace(modelName)) return "";
            string trimmed = modelName.Trim();
            string cleaned = EffortSuffixRegex.Replace(trimmed, "").Trim();
            return cleaned.Length > 0 ? cleaned : trimmed;
        }

        public static List<string> GetDistinctBaseModels(IEnumerable<string> models)
        {
            var result = new List<string>();
            if (models == null) return result;
            foreach (string raw in models)
            {
                string name = StripEffortLevel(raw);
                if (name.Length > 0 && !ContainsIgnoreCase(result, name))
                {
                    result.Add(name);
                }
            }
            return result;
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            foreach (string item in list)
            {
                if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static string FormatShortSummary(QuotaSnapshot q)
        {
            if (q == null || q.Groups == null || q.Groups.Count == 0) return "";
            var parts = new List<string>();
            foreach (QuotaGroup g in q.Groups)
            {
                if (g.Buckets == null) continue;
                foreach (QuotaBucket b in g.Buckets)
                {
                    if (b.RemainingFraction < 0) continue;
                    int pct = (int)Math.Round(Math.Max(0, Math.Min(1, b.RemainingFraction)) * 100.0);
                    string label = string.Equals(b.Window, "5h", StringComparison.OrdinalIgnoreCase)
                        ? I18n.T("۵ ساعته", "5h")
                        : (string.Equals(b.Window, "weekly", StringComparison.OrdinalIgnoreCase) ? I18n.T("هفتگی", "Weekly") : b.Window);
                    parts.Add(label + ": " + pct + "%");
                }
            }
            return string.Join("  •  ", parts.ToArray());
        }

        public static string FormatDetailedReport(ProfileItem profile)
        {
            var sb = new StringBuilder();
            sb.AppendLine(I18n.T("اکانت: ", "Account: ") + profile.DisplayName);
            QuotaSnapshot q = profile.Quota;
            if (q == null)
            {
                sb.AppendLine(I18n.T("اطلاعات سهمیه هنوز دریافت نشده است.", "Quota has not been synced yet."));
                return sb.ToString();
            }

            DateTime updatedUtc;
            if (DateTime.TryParse(q.UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out updatedUtc))
            {
                sb.AppendLine(I18n.T("آخرین همگام‌سازی: ", "Last synced: ") + updatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            }

            sb.AppendLine();
            foreach (QuotaGroup g in q.Groups)
            {
                sb.AppendLine("■ " + g.Name);
                if (!string.IsNullOrWhiteSpace(g.Description))
                {
                    sb.AppendLine("  " + g.Description);
                }
                foreach (QuotaBucket b in g.Buckets)
                {
                    int pct = b.RemainingFraction >= 0
                        ? (int)Math.Round(Math.Max(0, Math.Min(1, b.RemainingFraction)) * 100.0)
                        : -1;
                    string resetLocal = "";
                    DateTime resetUtc;
                    if (DateTime.TryParse(b.ResetTime, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out resetUtc))
                    {
                        resetLocal = I18n.T(" (ریست: ", " (Resets: ") + resetUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ")";
                    }
                    sb.AppendLine("  - " + b.Name + ": " + (pct >= 0 ? pct + "%" : I18n.T("نامشخص", "Unknown")) + resetLocal);
                }
                sb.AppendLine();
            }

            var distinctModels = GetDistinctBaseModels(q.AvailableModels);
            if (distinctModels.Count > 0)
            {
                sb.AppendLine(I18n.T("■ مدل‌های در دسترس (", "■ Available models (") + distinctModels.Count + "):");
                foreach (string m in distinctModels)
                {
                    sb.AppendLine("  - " + m);
                }
            }

            return sb.ToString();
        }

        private static string TruncateDetail(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string single = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return single.Length > 180 ? single.Substring(0, 180) + "..." : single;
        }

        private static int RunProcess(string fileName, string args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = "";
            stderr = "";
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using (var proc = Process.Start(psi))
            {
                if (proc == null) return -1;
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try
                    {
                        using (var tk = Process.Start(new ProcessStartInfo
                        {
                            FileName = "taskkill.exe",
                            Arguments = "/T /F /PID " + proc.Id,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        }))
                        {
                            if (tk != null) tk.WaitForExit(3000);
                        }
                    }
                    catch { }
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    return -2;
                }
                stdout = outTask.Result ?? "";
                stderr = errTask.Result ?? "";
                return proc.ExitCode;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as Dictionary<string, object>;
        }

        private static object[] GetList(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as object[];
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return Convert.ToString(dict[key], CultureInfo.InvariantCulture);
        }

        private static double GetDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            double v;
            if (double.TryParse(Convert.ToString(dict[key], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return fallback;
        }
    }
}
