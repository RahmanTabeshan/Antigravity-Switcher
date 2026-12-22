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
        private const string PendingJournalFileName = "quotaswap.pending.dpapi";
        private const string MarkerFileName = "quotaswap.marker";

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

        internal static string GetPendingJournalPath(ProfileStore store)
        {
            return Path.Combine(store.RootDir, PendingJournalFileName);
        }

        internal static string GetMarkerPath(ProfileStore store)
        {
            return Path.Combine(store.RootDir, MarkerFileName);
        }

        internal static bool HasPendingJournal(ProfileStore store)
        {
            return store != null && Program.FileMayExistFailClosed(GetPendingJournalPath(store));
        }

        internal static DateTime GetEffectiveQuotaSwapDefaultStorageWriteUtc(ProfileStore store)
        {
            DateTime mem = LastQuotaSwapDefaultStorageWriteUtc;
            DateTime disk = GetDiskQuotaSwapMarkerUtc(store);
            return disk > mem ? disk : mem;
        }

        private static DateTime GetDiskQuotaSwapMarkerUtc(ProfileStore store)
        {
            if (store == null) return DateTime.MinValue;
            try
            {
                string markerPath = GetMarkerPath(store);
                if (File.Exists(markerPath))
                {
                    string raw = File.ReadAllText(markerPath, Encoding.UTF8).Trim();
                    long ticks;
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) &&
                        ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                    {
                        return new DateTime(ticks, DateTimeKind.Utc);
                    }
                }
            }
            catch
            {
            }
            return DateTime.MinValue;
        }

        private static void UpdateLastQuotaSwapMarkerMonotonic(DateTime utc)
        {
            long targetTicks = utc.ToUniversalTime().Ticks;
            while (true)
            {
                long current = Interlocked.Read(ref _lastQuotaSwapDefaultStorageTicks);
                if (targetTicks <= current) return;
                if (Interlocked.CompareExchange(ref _lastQuotaSwapDefaultStorageTicks, targetTicks, current) == current) return;
            }
        }

        internal static bool PersistQuotaSwapMarker(ProfileStore store, DateTime storageWriteUtc)
        {
            if (store == null || storageWriteUtc == DateTime.MinValue) return false;
            DateTime utc = storageWriteUtc.ToUniversalTime();
            DateTime existingDisk = GetDiskQuotaSwapMarkerUtc(store);
            if (existingDisk >= utc)
            {
                // Keep both disk and in-memory marker strictly monotonic
                UpdateLastQuotaSwapMarkerMonotonic(existingDisk);
                return true;
            }

            string markerPath = GetMarkerPath(store);
            string tmp = markerPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(store.RootDir);
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(utc.Ticks.ToString(CultureInfo.InvariantCulture));
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }

                int attempts = 0;
                while (true)
                {
                    try
                    {
                        if (File.Exists(markerPath))
                        {
                            File.Replace(tmp, markerPath, null, true);
                        }
                        else
                        {
                            File.Move(tmp, markerPath);
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        attempts++;
                        if (attempts >= 4) throw;
                        Thread.Sleep(50 * attempts);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        attempts++;
                        if (attempts >= 4) throw;
                        Thread.Sleep(50 * attempts);
                    }
                }

                // Update in-memory marker monotonically ONLY after disk persistence succeeded
                UpdateLastQuotaSwapMarkerMonotonic(utc);
                return true;
            }
            catch (Exception ex)
            {
                Program.LogStep("QuotaSwap marker persist FAILED: " + ex.GetType().Name + ": " + ex.Message);
                TryDeleteFile(tmp);
                return false;
            }
        }

        /// <summary>
        /// If a previous QuotaSwap was killed or failed to restore, recovers the
        /// DPAPI-encrypted live credential snapshot from quotaswap.pending.dpapi.
        /// Call while NOT holding switcher.agylock (it acquires it only if a journal exists).
        /// </summary>
        public static bool RecoverPendingQuotaSwap(ProfileStore store)
        {
            if (store == null || !HasPendingJournal(store)) return false;
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 5000))
            {
                if (lockHandle == null) return false;
                return RecoverPendingQuotaSwapUnderLock(store);
            }
        }

        internal static bool RecoverPendingQuotaSwapUnderLock(ProfileStore store)
        {
            return RecoverPendingQuotaSwapUnderLock(
                store,
                CredentialVault.ApplyLiveCredentials,
                ProfileStore.GetDefaultAntigravityDataDir()
            );
        }

        internal static bool RecoverPendingQuotaSwapUnderLock(
            ProfileStore store,
            Action<List<CredentialEntry>> applyLive,
            string defaultSystemDataDir)
        {
            string journalPath = GetPendingJournalPath(store);
            if (!Program.FileMayExistFailClosed(journalPath)) return false;
            List<CredentialEntry> entries = null;
            try
            {
                entries = CredentialVault.LoadSnapshotFile(journalPath);
                // Persist default app_storage.json marker BEFORE applying credentials / deleting journal:
                // if marker persistence fails persistently (e.g. read-only/ACL), fail fast WITHOUT
                // repeatedly overwriting live Credential Manager on every subsequent startup/sync.
                DateTime beforeUtc;
                if (!TryGetDefaultAppStorageWriteTimeUtc(defaultSystemDataDir, out beforeUtc))
                {
                    Program.LogStep("QuotaSwap RECOVERY aborted: could not stat default app_storage.json");
                    return false;
                }
                if (beforeUtc != DateTime.MinValue && !PersistQuotaSwapMarker(store, beforeUtc))
                {
                    Program.LogStep("QuotaSwap RECOVERY aborted before apply because marker persistence failed");
                    return false;
                }
                applyLive(entries);
                DateTime afterUtc;
                if (!TryGetDefaultAppStorageWriteTimeUtc(defaultSystemDataDir, out afterUtc))
                {
                    Program.LogStep("QuotaSwap RECOVERY kept journal: could not re-stat default app_storage.json after apply");
                    return false;
                }
                if (afterUtc != DateTime.MinValue && afterUtc != beforeUtc && !PersistQuotaSwapMarker(store, afterUtc))
                {
                    Program.LogStep("QuotaSwap RECOVERY kept journal: post-apply marker persistence failed");
                    return false;
                }
                if (!TryDeleteFile(journalPath))
                {
                    Program.LogStep("QuotaSwap RECOVERY FAILED: could not remove pending journal");
                    return false;
                }
                Program.LogStep("QuotaSwap RECOVERED from pending journal");
                return true;
            }
            catch (Exception ex)
            {
                Program.LogStep("QuotaSwap RECOVERY FAILED: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
            finally
            {
                CredentialVault.ClearEntriesInMemory(entries);
            }
        }

        private static bool TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    File.Delete(path);
                    return true;
                }
                catch (FileNotFoundException) { return true; }
                catch (DirectoryNotFoundException) { return true; }
                catch (IOException)
                {
                    if (attempt < 3) Thread.Sleep(50 * (attempt + 1));
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 3) Thread.Sleep(50 * (attempt + 1));
                }
                catch (Exception ex)
                {
                    Program.LogStep("TryDeleteFile FAILED: " + ex.GetType().Name);
                    return false;
                }
            }
            Program.LogStep("TryDeleteFile FAILED after retries");
            return false;
        }

        private static bool TryGetDefaultAppStorageWriteTimeUtc(string defaultSystemDataDir, out DateTime writeUtc)
        {
            writeUtc = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(defaultSystemDataDir)) return true;
            string path = Path.Combine(defaultSystemDataDir, "app_storage.json");
            try
            {
                File.GetAttributes(path);
                DateTime ts = File.GetLastWriteTimeUtc(path);
                // .NET 4.0 returns 1601-01-01Z (FILETIME 0) instead of throwing if the file vanishes between calls
                if (ts == DateTime.FromFileTimeUtc(0)) return false;
                writeUtc = ts;
                return true;
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch
            {
                return false;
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
                if (dir.Length < 3 || !char.IsLetter(dir[0]) || dir[1] != ':' || (dir[2] != '\\' && dir[2] != '/')) continue;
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
            return FetchActiveQuotaAndModels(out errorMessage, true);
        }

        public static QuotaSnapshot FetchActiveQuotaAndModels(out string errorMessage, bool includeModels)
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
                if (usageExit == -2)
                {
                    errorMessage = I18n.T(
                        "خواندن سهمیه از ابزار agy.exe به پایان زمان مجاز (timeout) رسید.",
                        "Reading quota from agy.exe timed out."
                    );
                    return null;
                }
                string detail = TruncateDetail(usageErr);
                if (!string.IsNullOrEmpty(usageErr) &&
                    usageErr.IndexOf("Eligibility check failed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorMessage = I18n.T(
                        "بررسی واجدشرایط بودن این اکانت در agy.exe ناموفق بود (ممکن است موقعیت جغرافیایی/IPv6 یا منطقهٔ حساب پشتیبانی نشود).",
                        "Eligibility check failed in agy.exe for this account (location/IPv6 or account region may not be supported)."
                    ) + (detail.Length > 0 ? "\n" + detail : "");
                    return null;
                }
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

            // Fetch available models (best-effort; skipped during inactive QuotaSwap when models are already cached to halve swap window)
            if (includeModels)
            {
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
            }

            return snapshot;
        }

        /// <summary>
        /// Safely refreshes quota &amp; available models for a specific profile (active or inactive).
        /// Method A: official agy.exe CLI (active directly, inactive via QuotaSwap).
        /// If method A fails, falls back to method B: an isolated temporary language_server.exe
        /// with a self-generated CSRF token (no process memory scanning).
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
            if (store == null || string.IsNullOrWhiteSpace(targetId))
            {
                errorMessage = I18n.T("پروفایل انتخاب‌شده نامعتبر است.", "Invalid profile.");
                return null;
            }

            // Method A: official agy.exe CLI (with QuotaSwap for inactive profiles)
            string methodAError;
            bool skipFallback;
            QuotaSnapshot snap = FetchQuotaForProfileViaAgy(store, activeProfileId, targetId, out methodAError, out skipFallback);
            if (snap != null)
            {
                PreserveAvailableModels(store, targetId, snap);
                errorMessage = null;
                return snap;
            }
            if (skipFallback)
            {
                errorMessage = string.IsNullOrWhiteSpace(methodAError)
                    ? I18n.T("خواندن سهمیه ناموفق بود.", "Failed to read quota.")
                    : methodAError;
                return null;
            }

            // Method A failed -> Method B: local language_server RPC fallback
            Program.LogStep("QuotaSync methodA failed target=" + targetId + "; trying language_server fallback");
            string fallbackError = null;
            QuotaSnapshot fallback = null;
            try
            {
                fallback = LanguageServerQuota.TryFetchFallback(store, targetId, out fallbackError);
            }
            catch (Exception ex)
            {
                fallback = null;
                fallbackError = ex.Message;
            }

            if (fallback != null)
            {
                PreserveAvailableModels(store, targetId, fallback);
                errorMessage = null;
                return fallback;
            }

            string primary = string.IsNullOrWhiteSpace(methodAError)
                ? I18n.T("خواندن سهمیه ناموفق بود.", "Failed to read quota.")
                : methodAError;
            if (!string.IsNullOrWhiteSpace(fallbackError))
            {
                errorMessage = primary + "\n" + I18n.T(
                    "روش جایگزین (language_server) هم ناموفق بود: ",
                    "Fallback method (language_server) also failed: "
                ) + fallbackError;
            }
            else
            {
                errorMessage = primary;
            }
            return null;
        }

        /// <summary>
        /// Method B returns only quota groups (no model list). Keep the previously cached
        /// available models for the profile so the model count/chips do not disappear.
        /// </summary>
        internal static void PreserveAvailableModels(ProfileStore store, string targetId, QuotaSnapshot snap)
        {
            if (store == null || snap == null) return;
            if (snap.AvailableModels == null) snap.AvailableModels = new List<string>();
            if (snap.AvailableModels.Count > 0) return;
            try
            {
                SwitcherConfig latest = store.TryReloadExisting();
                ProfileItem p = store.FindById(latest, targetId);
                if (p != null && p.Quota != null && p.Quota.AvailableModels != null && p.Quota.AvailableModels.Count > 0)
                {
                    snap.AvailableModels = new List<string>(p.Quota.AvailableModels);
                }
            }
            catch
            {
            }
        }

        private static QuotaSnapshot FetchQuotaForProfileViaAgy(
            ProfileStore store,
            string activeProfileId,
            string targetId,
            out string errorMessage,
            out bool skipFallback)
        {
            errorMessage = null;
            skipFallback = false;
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 8000))
            {
                if (lockHandle == null)
                {
                    skipFallback = true;
                    errorMessage = I18n.T(
                        "یک عملیات دیگر در حال انجام است. چند ثانیه بعد دوباره تلاش کنید.",
                        "Another operation is currently in progress. Please try again in a few seconds."
                    );
                    return null;
                }

                // Recover any interrupted switch or QuotaSwap before reading or modifying live credentials
                if (Program.HasPendingSwitchJournal(store) && !Program.RecoverPendingSwitchUnderLock(store))
                {
                    skipFallback = true;
                    errorMessage = I18n.T(
                        "بازیابی جابه‌جایی نیمه‌تمام قبلی ناموفق بود. لطفاً اکانت فعال خود را بررسی کنید.",
                        "Failed to recover a previously interrupted switch. Please verify your active account."
                    );
                    return null;
                }
                if (HasPendingJournal(store) && !RecoverPendingQuotaSwapUnderLock(store))
                {
                    skipFallback = true;
                    errorMessage = I18n.T(
                        "بازیابی نشست نیمه‌تمام قبلی ناموفق بود. لطفاً اکانت فعال خود را بررسی کنید.",
                        "Failed to recover a previously interrupted quota swap. Please verify your active account."
                    );
                    return null;
                }

                // Reload authoritative ActiveProfileId under the lock (fail closed if unreadable)
                SwitcherConfig latestCfg = store.TryReloadExisting();
                if (latestCfg == null)
                {
                    skipFallback = true;
                    errorMessage = I18n.T(
                        "فایل تنظیمات برای تشخیص اکانت فعال قابل خواندن نبود.",
                        "Could not read profiles.json to verify the active account."
                    );
                    return null;
                }
                string effectiveActiveId = latestCfg.ActiveProfileId;

                bool isActive = string.Equals(targetId, effectiveActiveId, StringComparison.OrdinalIgnoreCase);
                if (isActive)
                {
                    // Active profile requires no credential swap — do NOT record quotaswap.marker here
                    // so a legitimate first-time Gmail discovery for default is never suppressed.
                    return FetchActiveQuotaAndModels(out errorMessage, true);
                }

                // Pre-check agy.exe availability BEFORE swapping live Credential Manager
                if (string.IsNullOrEmpty(FindAgyCli()))
                {
                    errorMessage = I18n.T(
                        "ابزار رسمی agy.exe پیدا نشد (مسیر پیش‌فرض: %LOCALAPPDATA%\\agy\\bin\\agy.exe).",
                        "Official agy.exe CLI was not found (expected at %LOCALAPPDATA%\\agy\\bin\\agy.exe)."
                    );
                    return null;
                }

                string safeTargetId;
                try
                {
                    safeTargetId = ProfileStore.SanitizeProfileId(targetId);
                }
                catch (ArgumentException)
                {
                    skipFallback = true;
                    errorMessage = I18n.T("شناسهٔ پروفایل نامعتبر است.", "Invalid profile ID.");
                    return null;
                }
                string targetVaultDir = Path.Combine(store.ProfilesDir, safeTargetId);
                if (!CredentialVault.HasSavedVault(targetVaultDir))
                {
                    errorMessage = I18n.T(
                        "این اکانت هنوز نشست ذخیره‌شده ندارد. ابتدا یک بار روی آن سوییچ و وارد شوید.",
                        "This account has no saved session yet. Switch to it and sign in once first."
                    );
                    return null;
                }

                ProfileItem targetItem = store.FindById(latestCfg, targetId);
                bool needModels = targetItem == null || targetItem.Quota == null ||
                                  targetItem.Quota.AvailableModels == null || targetItem.Quota.AvailableModels.Count == 0;

                bool fatalSwapFailure;
                QuotaSnapshot snap = ExecuteQuotaSwap(
                    store,
                    safeTargetId,
                    CredentialVault.ReadLiveCredentials,
                    delegate
                    {
                        bool recovered;
                        List<CredentialEntry> loaded = CredentialVault.LoadVault(targetVaultDir, out recovered);
                        if (recovered) Program.LogStep("QuotaSync vault recovered from backup target=" + safeTargetId);
                        return loaded;
                    },
                    CredentialVault.ApplyLiveCredentials,
                    delegate(out string fetchErr)
                    {
                        return FetchActiveQuotaAndModels(out fetchErr, needModels);
                    },
                    ProfileStore.GetDefaultAntigravityDataDir(),
                    out errorMessage,
                    out fatalSwapFailure
                );
                if (fatalSwapFailure) skipFallback = true;
                return snap;
            }
        }

        internal delegate QuotaSnapshot QuotaFetchFunc(out string errorMessage);

        internal static QuotaSnapshot ExecuteQuotaSwap(
            ProfileStore store,
            string safeTargetId,
            Func<List<CredentialEntry>> readLive,
            Func<List<CredentialEntry>> loadTarget,
            Action<List<CredentialEntry>> applyLive,
            QuotaFetchFunc fetchQuota,
            out string errorMessage)
        {
            bool fatalSwapFailure;
            return ExecuteQuotaSwap(
                store,
                safeTargetId,
                readLive,
                loadTarget,
                applyLive,
                fetchQuota,
                ProfileStore.GetDefaultAntigravityDataDir(),
                out errorMessage,
                out fatalSwapFailure
            );
        }

        internal static QuotaSnapshot ExecuteQuotaSwap(
            ProfileStore store,
            string safeTargetId,
            Func<List<CredentialEntry>> readLive,
            Func<List<CredentialEntry>> loadTarget,
            Action<List<CredentialEntry>> applyLive,
            QuotaFetchFunc fetchQuota,
            string defaultSystemDataDir,
            out string errorMessage)
        {
            bool fatalSwapFailure;
            return ExecuteQuotaSwap(
                store,
                safeTargetId,
                readLive,
                loadTarget,
                applyLive,
                fetchQuota,
                defaultSystemDataDir,
                out errorMessage,
                out fatalSwapFailure
            );
        }

        internal static QuotaSnapshot ExecuteQuotaSwap(
            ProfileStore store,
            string safeTargetId,
            Func<List<CredentialEntry>> readLive,
            Func<List<CredentialEntry>> loadTarget,
            Action<List<CredentialEntry>> applyLive,
            QuotaFetchFunc fetchQuota,
            string defaultSystemDataDir,
            out string errorMessage,
            out bool fatalSwapFailure)
        {
            errorMessage = null;
            fatalSwapFailure = false;
            List<CredentialEntry> liveSnapshot = null;
            List<CredentialEntry> targetCreds = null;
            bool journalWritten = false;
            bool attemptSwap = false;
            bool restoreFailed = false;
            bool markerFailed = false;
            bool journalDeleteFailed = false;
            QuotaSnapshot result = null;
            string journalPath = GetPendingJournalPath(store);
            DateTime defaultStorageBeforeUtc;
            bool beforeStatOk = TryGetDefaultAppStorageWriteTimeUtc(defaultSystemDataDir, out defaultStorageBeforeUtc);
            if (!beforeStatOk)
            {
                fatalSwapFailure = true;
                errorMessage = I18n.T(
                    "امکان بررسی زمان تغییر app_storage.json اکانت پیش‌فرض وجود نداشت؛ برای ایمنی عملیات همگام‌سازی انجام نشد.",
                    "Could not inspect default app_storage.json timestamp; quota swap aborted for safety."
                );
                return null;
            }
            Interlocked.Increment(ref _quotaSwapDepth);

            try
            {
                liveSnapshot = readLive() ?? new List<CredentialEntry>();
                targetCreds = loadTarget();
                if (targetCreds == null || targetCreds.Count == 0)
                {
                    errorMessage = I18n.T("نشست ذخیره‌شدهٔ این اکانت خالی است.", "Saved session for this account is empty.");
                    return null;
                }

                // Write encrypted recovery journal BEFORE touching live Credential Manager
                CredentialVault.SaveSnapshotFileAtomic(journalPath, liveSnapshot);
                journalWritten = true;

                // Mark swap started BEFORE calling applyLive so partial failures still roll back
                attemptSwap = true;
                Program.LogStep("QuotaSwap START target=" + safeTargetId);
                applyLive(targetCreds);

                result = fetchQuota(out errorMessage);
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("خطا در خواندن سهمیهٔ این اکانت: ", "Failed to read quota for this account: ") + ex.Message;
                result = null;
            }
            finally
            {
                bool markerOk = true;
                DateTime recordedMarkerUtc = defaultStorageBeforeUtc;
                if (attemptSwap)
                {
                    // Persist default app_storage.json marker BEFORE clearing pending journal (gap-free cross-process guard)
                    DateTime defaultStorageAfterUtc;
                    if (!TryGetDefaultAppStorageWriteTimeUtc(defaultSystemDataDir, out defaultStorageAfterUtc))
                    {
                        markerOk = false;
                    }
                    else if (defaultStorageAfterUtc != DateTime.MinValue && defaultStorageAfterUtc != defaultStorageBeforeUtc)
                    {
                        markerOk = PersistQuotaSwapMarker(store, defaultStorageAfterUtc);
                        if (markerOk) recordedMarkerUtc = defaultStorageAfterUtc;
                    }
                }

                if (attemptSwap && liveSnapshot != null)
                {
                    bool restored = false;
                    for (int attempt = 1; attempt <= 2; attempt++)
                    {
                        try
                        {
                            applyLive(liveSnapshot);
                            restored = true;
                            Program.LogStep("QuotaSwap RESTORED target=" + safeTargetId);
                            break;
                        }
                        catch (Exception rbEx)
                        {
                            Program.LogStep("QuotaSwap RESTORE ATTEMPT " + attempt + " FAILED target=" + safeTargetId + ": " + rbEx.GetType().Name);
                            if (attempt == 1) Thread.Sleep(150);
                        }
                    }

                    if (restored)
                    {
                        // Re-check default app_storage.json mtime AFTER applyLive finishes so a write
                        // occurring between pre-restore stat and restore completion cannot bypass the marker.
                        DateTime defaultStoragePostRestoreUtc;
                        if (!TryGetDefaultAppStorageWriteTimeUtc(defaultSystemDataDir, out defaultStoragePostRestoreUtc))
                        {
                            markerOk = false;
                        }
                        else if (defaultStoragePostRestoreUtc != DateTime.MinValue &&
                                 defaultStoragePostRestoreUtc != recordedMarkerUtc &&
                                 !PersistQuotaSwapMarker(store, defaultStoragePostRestoreUtc))
                        {
                            markerOk = false;
                        }

                        if (journalWritten)
                        {
                            if (!markerOk)
                            {
                                markerFailed = true;
                                Program.LogStep("QuotaSwap keeping pending journal because marker persistence failed");
                            }
                            else if (!TryDeleteFile(journalPath))
                            {
                                journalDeleteFailed = true;
                                Program.LogStep("QuotaSwap ERROR: could not delete pending journal after restore");
                            }
                        }
                    }
                    else
                    {
                        restoreFailed = true;
                        Program.LogStep("QuotaSwap RESTORE FAILED target=" + safeTargetId + "; pending journal kept");
                    }
                }
                else if (journalWritten)
                {
                    TryDeleteFile(journalPath);
                }

                CredentialVault.ClearEntriesInMemory(liveSnapshot);
                CredentialVault.ClearEntriesInMemory(targetCreds);
                Interlocked.Decrement(ref _quotaSwapDepth);

                if (restoreFailed)
                {
                    errorMessage = I18n.T(
                        "بازیابی نشست اکانت فعال پس از خواندن سهمیه ناموفق بود. نسخهٔ بازیابی رمزگذاری‌شده ذخیره شد و در اجرای بعدی به‌صورت خودکار بازیابی می‌شود.",
                        "Failed to restore the active account session after reading quota. An encrypted recovery journal was kept and will auto-restore on the next run."
                    );
                }
                else if (markerFailed)
                {
                    errorMessage = I18n.T(
                        "ثبت نشانگر ایمنی همگام‌سازی روی دیسک ناموفق بود؛ ژورنال بازیابی برای حفاظت از ایمیل اکانت پیش‌فرض حفظ شد.",
                        "Failed to persist the quota-swap safety marker; the recovery journal was kept to protect the default account e-mail."
                    );
                }
                else if (journalDeleteFailed)
                {
                    errorMessage = I18n.T(
                        "حذف ژورنال بازیابی پس از بازیابی نشست ناموفق بود؛ لطفاً پیش از ادامه دسترسی فایل را بررسی کنید.",
                        "Failed to delete the quota-swap recovery journal after restoring the session; please check file permissions before continuing."
                    );
                }
            }

            fatalSwapFailure = restoreFailed || markerFailed || journalDeleteFailed;
            return fatalSwapFailure ? null : result;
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
                if (g == null || g.Buckets == null) continue;
                foreach (QuotaBucket b in g.Buckets)
                {
                    if (b == null || double.IsNaN(b.RemainingFraction) || double.IsInfinity(b.RemainingFraction) || b.RemainingFraction < 0) continue;
                    int pct = (int)Math.Round(Math.Max(0, Math.Min(1, b.RemainingFraction)) * 100.0);
                    string win = b.Window ?? "";
                    string label = string.Equals(win, "5h", StringComparison.OrdinalIgnoreCase)
                        ? I18n.T("۵ ساعته", "5h")
                        : (string.Equals(win, "weekly", StringComparison.OrdinalIgnoreCase) ? I18n.T("هفتگی", "Weekly") : win);
                    parts.Add(label + ": " + pct + "%");
                }
            }
            return string.Join("  •  ", parts.ToArray());
        }

        public static string FormatDetailedReport(ProfileItem profile)
        {
            if (profile == null) return "";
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
                sb.AppendLine(I18n.T("آخرین همگام‌سازی: ", "Last synced: ") + updatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            }

            sb.AppendLine();
            if (q.Groups != null)
            {
                foreach (QuotaGroup g in q.Groups)
                {
                    if (g == null) continue;
                    sb.AppendLine("■ " + g.Name);
                    if (!string.IsNullOrWhiteSpace(g.Description))
                    {
                        sb.AppendLine("  " + g.Description);
                    }
                    if (g.Buckets != null)
                    {
                        foreach (QuotaBucket b in g.Buckets)
                        {
                            if (b == null) continue;
                            int pct = (!double.IsNaN(b.RemainingFraction) && !double.IsInfinity(b.RemainingFraction) && b.RemainingFraction >= 0)
                                ? (int)Math.Round(Math.Max(0, Math.Min(1, b.RemainingFraction)) * 100.0)
                                : -1;
                            string resetLocal = "";
                            DateTime resetUtc;
                            if (DateTime.TryParse(b.ResetTime, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out resetUtc))
                            {
                                resetLocal = I18n.T(" (ریست: ", " (Resets: ") + resetUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")";
                            }
                            sb.AppendLine("  - " + b.Name + ": " + (pct >= 0 ? pct + "%" : I18n.T("نامشخص", "Unknown")) + resetLocal);
                        }
                    }
                    sb.AppendLine();
                }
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
            return NativeProcess.RunBoundedProcess(fileName, args, timeoutMs, 2 * 1024 * 1024, out stdout, out stderr);
        }

        internal static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as Dictionary<string, object>;
        }

        internal static object[] GetList(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key)) return null;
            return dict[key] as object[];
        }

        internal static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return "";
            return Convert.ToString(dict[key], CultureInfo.InvariantCulture);
        }

        internal static double GetDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return fallback;
            double v;
            if (double.TryParse(Convert.ToString(dict[key], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) return fallback;
                return v;
            }
            return fallback;
        }
    }
}
