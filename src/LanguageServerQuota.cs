using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AntigravitySwitcher
{
    /// <summary>
    /// Fallback quota provider ("method B") used when agy.exe fails.
    /// Spawns an isolated, temporary language_server.exe with a self-generated CSRF token
    /// (no process memory scanning):
    /// - Active profile (or running instance signed in with the target e-mail): uses the
    ///   live credentials directly (no credential swap).
    /// - Inactive profile: temporarily swaps the target profile's unified credential into the
    ///   Credential Manager (same QuotaSwap journal/rollback as agy), spawns the temporary
    ///   language_server, and queries its local RPC.
    /// Never logs, prints, or persists any token or secret.
    /// </summary>
    internal static class LanguageServerQuota
    {
        private const string QuotaRpcPath = "/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary";
        private const string CsrfHeaderName = "x-codeium-csrf-token";
        private const string UnifiedCredentialTarget = "gemini:antigravity-unified";
        private const string TempPidRegistryFileName = "templs.pids";
        private const string TempAppDataPrefix = "agy-quota-";

        private static readonly Regex PortLineRegex = new Regex(
            @"listening on random port at (\d+) for HTTP",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        );
        private static readonly Regex UserDataDirRegex = new Regex(
            @"(?:^|\s)--user-data-dir(?:\s*=\s*|\s+)(?:""([^""]+)""|(\S+))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        );
        private static readonly Regex VersionRegex = new Regex(@"\d+(\.\d+)+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private const int MaxRpcResponseBytes = 2 * 1024 * 1024;

        private static readonly object TempPidRegistryLock = new object();

        /// <summary>
        /// Entry point called by QuotaService after agy.exe failed.
        /// </summary>
        public static QuotaSnapshot TryFetchFallback(ProfileStore store, string targetId, out string errorMessage)
        {
            errorMessage = null;
            if (store == null || string.IsNullOrWhiteSpace(targetId))
            {
                errorMessage = I18n.T("پروفایل انتخاب‌شده نامعتبر است.", "Invalid profile.");
                return null;
            }

            SwitcherConfig latest = store.TryReloadExisting();
            if (latest == null)
            {
                errorMessage = I18n.T("فایل تنظیمات برای روش جایگزین قابل خواندن نبود.", "Could not read profiles.json for the fallback method.");
                return null;
            }
            ProfileItem target = store.FindById(latest, targetId);
            if (target == null)
            {
                errorMessage = I18n.T("پروفایل انتخاب‌شده پیدا نشد: ", "Selected profile not found: ") + targetId;
                return null;
            }

            MainCommandLineProbe probe = new MainCommandLineProbe();
            string tempError;
            QuotaSnapshot viaTemp = TryFetchViaTemporaryLanguageServer(store, target, probe, out tempError);
            if (viaTemp != null) return viaTemp;

            errorMessage = tempError;
            return null;
        }

        // ------------------------------------------------------------------
        // Active Antigravity instance command-line probe
        // ------------------------------------------------------------------

        /// <summary>
        /// Caches the WMI/PowerShell query for Antigravity.exe command lines so one fallback attempt
        /// does not spawn PowerShell repeatedly. A null result
        /// means the query itself failed (unknown), not "no instance is running".
        /// </summary>
        private sealed class MainCommandLineProbe
        {
            private bool _loaded;
            private List<string> _cmdLines;

            public List<string> Get()
            {
                if (!_loaded)
                {
                    _cmdLines = GetAntigravityMainCommandLines();
                    _loaded = true;
                }
                return _cmdLines;
            }
        }

        private static bool? DoesRunningAntigravityUseProfile(ProfileStore store, ProfileItem target, List<string> cmdLines)
        {
            if (cmdLines == null) return null;

            string expectedDir;
            try { expectedDir = NormalizeDir(store.GetProfileDataDir(target)); }
            catch { return false; }

            return DoesCommandLinesUseProfile(cmdLines, expectedDir, target.IsDefaultSystemProfile);
        }

        /// <summary>
        /// Returns true only for a real main Antigravity process (not Chromium child processes and not
        /// the Antigravity sidecar helper launched as: Antigravity.exe --import=... main.mjs).
        /// </summary>
        internal static bool CommandLineIsMainAntigravityInstance(string cmdLine)
        {
            if (string.IsNullOrWhiteSpace(cmdLine)) return false;
            if (Regex.IsMatch(cmdLine, @"(?:^|\s)--type=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            if (Regex.IsMatch(cmdLine, @"(?:^|\s)--import=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            return true;
        }

        /// <summary>
        /// Pure helper: decides from Antigravity.exe command lines whether a running main instance
        /// uses the target profile. For the default system profile a main process without
        /// --user-data-dir counts as the default profile.
        /// </summary>
        internal static bool? DoesCommandLinesUseProfile(IEnumerable<string> cmdLines, string expectedDir, bool targetIsDefault)
        {
            if (cmdLines == null) return null;
            string expected = "";
            if (!string.IsNullOrEmpty(expectedDir))
            {
                try { expected = NormalizeDir(expectedDir); }
                catch { return false; }
            }
            foreach (string cmd in cmdLines)
            {
                if (!CommandLineIsMainAntigravityInstance(cmd)) continue;
                Match m = UserDataDirRegex.Match(cmd);
                if (m.Success)
                {
                    string dir = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                    string normalized;
                    try { normalized = NormalizeDir(dir); }
                    catch { continue; }
                    if (expected.Length > 0 && string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (targetIsDefault)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns the normalized data directory used by a running main Antigravity instance, or null
        /// for Chromium child / sidecar command lines or unparsable paths. A main instance started
        /// without --user-data-dir uses the default system profile directory.
        /// </summary>
        internal static string GetDataDirFromMainCommandLine(string cmdLine, string defaultDataDir)
        {
            if (!CommandLineIsMainAntigravityInstance(cmdLine)) return null;
            Match m = UserDataDirRegex.Match(cmdLine);
            if (m.Success)
            {
                string dir = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                try { return NormalizeDir(dir); }
                catch { return null; }
            }
            if (string.IsNullOrWhiteSpace(defaultDataDir)) return null;
            try { return NormalizeDir(defaultDataDir); }
            catch { return null; }
        }

        /// <summary>
        /// True only when at least one main Antigravity instance is listed AND every running main
        /// instance is signed in with the given account e-mail, read from the non-secret
        /// "agy.onboarding.lastLoginUsername" key of the app_storage.json in the data directory that
        /// instance uses. Conservative: unknown/empty e-mails, mixed accounts or failed command-line
        /// queries (null) all return false.
        /// </summary>
        internal static bool AllRunningInstancesSignedInAs(IEnumerable<string> cmdLines, string defaultDataDir, string targetEmail)
        {
            return AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, targetEmail, null);
        }

        internal static bool AllRunningInstancesSignedInAs(IEnumerable<string> cmdLines, string defaultDataDir, string targetEmail, ProfileStore store)
        {
            if (cmdLines == null) return false;
            string want = (targetEmail ?? "").Trim();
            if (want.Length == 0) return false;

            string normDefault = "";
            if (!string.IsNullOrWhiteSpace(defaultDataDir))
            {
                try { normDefault = NormalizeDir(defaultDataDir); } catch { normDefault = ""; }
            }
            bool swapActive = QuotaService.IsQuotaSwapInProgress || (store != null && QuotaService.HasPendingJournal(store));
            DateTime swapMarkerUtc = store != null
                ? QuotaService.GetEffectiveQuotaSwapDefaultStorageWriteUtc(store)
                : QuotaService.LastQuotaSwapDefaultStorageWriteUtc;

            int mainCount = 0;
            foreach (string cmd in cmdLines)
            {
                if (!CommandLineIsMainAntigravityInstance(cmd)) continue;
                mainCount++;
                string dir = GetDataDirFromMainCommandLine(cmd, defaultDataDir);
                if (string.IsNullOrEmpty(dir)) return false;

                bool isDefaultDir = false;
                if (normDefault.Length > 0)
                {
                    try { isDefaultDir = string.Equals(NormalizeDir(dir), normDefault, StringComparison.OrdinalIgnoreCase); }
                    catch { isDefaultDir = false; }
                }

                // Never trust default app_storage.json when a QuotaSwap is active, pending recovery,
                // or matches the recorded QuotaSwap write timestamp (agy.exe writes there during swaps).
                if (isDefaultDir && swapActive) return false;

                DateTime writeUtc;
                string email = ProfileStore.ReadLastLoginUsernameFromDir(dir, out writeUtc);
                if (isDefaultDir && swapMarkerUtc != DateTime.MinValue && writeUtc != DateTime.MinValue && writeUtc == swapMarkerUtc)
                    return false;

                if (string.IsNullOrWhiteSpace(email)) return false;
                if (!string.Equals(email.Trim(), want, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return mainCount > 0;
        }

        private static string NormalizeDir(string dir)
        {
            return Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static List<string> GetAntigravityMainCommandLines()
        {
            // Only called while Antigravity is running (fallback path). Try Get-CimInstance first,
            // falling back to Get-WmiObject on PowerShell 2.0 (Windows 7 / Server 2008 R2).
            return RunPowerShellLines(
                "if (Get-Command Get-CimInstance -ErrorAction SilentlyContinue) { " +
                "Get-CimInstance Win32_Process -Filter \"Name='Antigravity.exe'\" | ForEach-Object { $_.CommandLine } " +
                "} else { " +
                "Get-WmiObject Win32_Process -Filter \"Name='Antigravity.exe'\" | ForEach-Object { $_.CommandLine } " +
                "}",
                10000
            );
        }

        private static long GetProcessStartTicks(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return p.StartTime.ToUniversalTime().Ticks;
                }
            }
            catch
            {
                return 0;
            }
        }

        // ------------------------------------------------------------------
        // Inactive profile: temporary isolated language_server
        // ------------------------------------------------------------------

        private static QuotaSnapshot TryFetchViaTemporaryLanguageServer(ProfileStore store, ProfileItem target, MainCommandLineProbe probe, out string errorMessage)
        {
            errorMessage = null;
            string safeTargetId = ProfileStore.SanitizeProfileId(target.Id);
            string targetVaultDir = Path.Combine(store.ProfilesDir, safeTargetId);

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

                if (QuotaService.HasPendingJournal(store) && !QuotaService.RecoverPendingQuotaSwapUnderLock(store))
                {
                    errorMessage = I18n.T(
                        "بازیابی نشست نیمه‌تمام قبلی ناموفق بود. لطفاً اکانت فعال خود را بررسی کنید.",
                        "Failed to recover a previously interrupted quota swap. Please verify your active account."
                    );
                    return null;
                }

                SwitcherConfig latest = store.TryReloadExisting();
                if (latest == null)
                {
                    errorMessage = I18n.T("فایل تنظیمات قابل خواندن نبود.", "Could not read profiles.json.");
                    return null;
                }
                ProfileItem latestTarget = store.FindById(latest, target.Id);
                if (latestTarget == null)
                {
                    errorMessage = I18n.T("پروفایل انتخاب‌شده پیدا نشد: ", "Selected profile not found: ") + target.Id;
                    return null;
                }

                bool isActiveNow = string.Equals(latest.ActiveProfileId, latestTarget.Id, StringComparison.OrdinalIgnoreCase);
                bool hasVault = CredentialVault.HasSavedVault(targetVaultDir);

                string exe = Launcher.FindAntigravityExe(latest.AntigravityExePath);
                string lsExe = FindLanguageServerExe(exe);
                if (string.IsNullOrEmpty(lsExe))
                {
                    errorMessage = I18n.T(
                        "فایل اجرایی language_server.exe پیدا نشد؛ روش جایگزین در دسترس نیست.",
                        "language_server.exe was not found; the fallback method is unavailable."
                    );
                    return null;
                }
                string lsVersion = GetAntigravityVersion(exe, lsExe);
                if (string.IsNullOrEmpty(lsVersion))
                {
                    errorMessage = I18n.T(
                        "نسخهٔ Antigravity برای اجرای language_server موقت قابل تشخیص نبود.",
                        "Could not determine the Antigravity version required to start the temporary language_server."
                    );
                    return null;
                }

                // Decide whether the live Credential Manager session belongs to the target account:
                // - Active profile: yes when Antigravity is closed, when it runs with this profile's
                //   data dir, or when the running instance (another data dir, e.g. the default
                //   profile opened from the Start menu) is signed in with the SAME account e-mail.
                // - Inactive profile: only when the running instance is signed in with the SAME
                //   account e-mail (then no credential swap is needed at all).
                // - Otherwise the target's own saved vault has to be swapped in temporarily.
                bool liveSessionIsTarget = false;
                bool antigravityRunning = false;
                string noSessionError = null;
                string defaultDataDir = ProfileStore.GetDefaultAntigravityDataDir();
                if (isActiveNow)
                {
                    RunningStatus runningNow = !string.IsNullOrEmpty(exe) ? ProcessGuard.CheckRunning(exe) : null;
                    if (runningNow != null && !runningNow.IsRunning)
                    {
                        liveSessionIsTarget = true;
                    }
                    else
                    {
                        antigravityRunning = true;
                        List<string> cmdLines = probe.Get();
                        bool? runningUses = DoesRunningAntigravityUseProfile(store, latestTarget, cmdLines);
                        if (runningUses.HasValue && runningUses.Value)
                        {
                            liveSessionIsTarget = true;
                        }
                        else if (runningUses.HasValue && !runningUses.Value)
                        {
                            if (AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, latestTarget.AccountEmail, store))
                            {
                                liveSessionIsTarget = true;
                                Program.LogStep("QuotaSync tempLS live same-account target=" + safeTargetId);
                            }
                            else
                            {
                                noSessionError = I18n.T(
                                    "Antigravity در حال اجرا با پروفایل/اکانت دیگری کار می‌کند و این اکانت فعال هنوز نشست ذخیره‌شده ندارد. ابتدا یک بار روی آن سوییچ و وارد شوید.",
                                    "The running Antigravity instance uses a different profile/account and this active account has no saved session yet. Switch to it and sign in once first."
                                );
                            }
                        }
                        else
                        {
                            if (AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, latestTarget.AccountEmail, store))
                            {
                                liveSessionIsTarget = true;
                                Program.LogStep("QuotaSync tempLS live same-account target=" + safeTargetId);
                            }
                            else
                            {
                                noSessionError = I18n.T(
                                    "پروفایل Antigravity در حال اجرا قابل تأیید نبود و این اکانت نشست ذخیره‌شده ندارد؛ برای جلوگیری از ثبت سهمیهٔ اشتباه، روش جایگزین انجام نشد.",
                                    "Could not verify which profile the running Antigravity uses and this account has no saved session; the fallback was skipped to avoid recording the wrong account's quota."
                                );
                            }
                        }
                    }
                }
                else
                {
                    noSessionError = I18n.T(
                        "این اکانت هنوز نشست ذخیره‌شده ندارد. ابتدا یک بار روی آن سوییچ و وارد شوید.",
                        "This account has no saved session yet. Switch to it and sign in once first."
                    );
                    RunningStatus runningNow = !string.IsNullOrEmpty(exe) ? ProcessGuard.CheckRunning(exe) : null;
                    antigravityRunning = runningNow == null || runningNow.IsRunning;
                    if (!string.IsNullOrWhiteSpace(latestTarget.AccountEmail) &&
                        runningNow != null && runningNow.IsRunning &&
                        AllRunningInstancesSignedInAs(probe.Get(), defaultDataDir, latestTarget.AccountEmail, store))
                    {
                        liveSessionIsTarget = true;
                        Program.LogStep("QuotaSync tempLS live same-account target=" + safeTargetId);
                    }
                }

                if (liveSessionIsTarget)
                {
                    return RunTempLanguageServerWithLiveCredentials(safeTargetId, targetVaultDir, lsExe, lsVersion, true, out errorMessage);
                }

                if (!hasVault)
                {
                    errorMessage = noSessionError;
                    return null;
                }

                // Pre-check that the inactive vault has a unified credential BEFORE triggering a live swap
                bool precheckRecovered;
                List<CredentialEntry> precheckEntries = CredentialVault.LoadVault(targetVaultDir, out precheckRecovered);
                bool precheckHasUnified = HasUnifiedCredential(precheckEntries);
                CredentialVault.ClearEntriesInMemory(precheckEntries);
                if (precheckRecovered) Program.LogStep("QuotaSync tempLS vault recovered from backup target=" + safeTargetId);
                if (!precheckHasUnified)
                {
                    errorMessage = I18n.T(
                        "نشست ذخیره‌شدهٔ این اکانت اعتبارنامهٔ یکپارچه (unified) ندارد؛ برای روش جایگزین یک بار به آن سوییچ و وارد شوید.",
                        "This account's saved session has no unified credential; switch to it and sign in once to use the fallback method."
                    );
                    return null;
                }

                string vaultDir = targetVaultDir;
                bool safeToSaveSwappedVault = !antigravityRunning;
                QuotaService.QuotaFetchFunc fetch = delegate(out string fetchErr)
                {
                    fetchErr = null;
                    Program.LogStep("QuotaSync methodB tempLS START target=" + safeTargetId);
                    QuotaSnapshot snap = RunTempLanguageServerQuota(lsExe, lsVersion, out fetchErr);
                    // Only save refreshed live creds back into an inactive profile's vault when
                    // Antigravity is confirmed closed, preventing cross-account vault contamination.
                    if (snap != null && safeToSaveSwappedVault)
                    {
                        TrySaveRefreshedLiveVault(vaultDir);
                    }
                    return snap;
                };

                QuotaSnapshot result = QuotaService.ExecuteQuotaSwap(
                    store,
                    safeTargetId,
                    CredentialVault.ReadLiveCredentials,
                    delegate
                    {
                        bool recovered;
                        return CredentialVault.LoadVault(vaultDir, out recovered);
                    },
                    CredentialVault.ApplyLiveCredentials,
                    fetch,
                    out errorMessage
                );
                if (result != null)
                {
                    Program.LogStep("QuotaSync methodB tempLS OK target=" + safeTargetId);
                }
                return result;
            }
        }

        private static QuotaSnapshot RunTempLanguageServerWithLiveCredentials(string safeTargetId, string vaultDir, string lsExe, string lsVersion, bool saveRefreshedVault, out string errorMessage)
        {
            errorMessage = null;
            List<CredentialEntry> liveNow = CredentialVault.ReadLiveCredentials();
            bool hasUnified = HasUnifiedCredential(liveNow);
            CredentialVault.ClearEntriesInMemory(liveNow);
            if (!hasUnified)
            {
                errorMessage = I18n.T(
                    "نشست اکانت فعال اعتبارنامهٔ یکپارچه (unified) ندارد؛ برای روش جایگزین یک بار به آن سوییچ و وارد شوید.",
                    "The active account session has no unified credential; switch to it and sign in once to use the fallback method."
                );
                return null;
            }

            Program.LogStep("QuotaSync methodB tempLS(live) START target=" + safeTargetId);
            QuotaSnapshot snap = RunTempLanguageServerQuota(lsExe, lsVersion, out errorMessage);
            if (snap == null) return null;
            if (saveRefreshedVault)
            {
                TrySaveRefreshedLiveVault(vaultDir);
            }
            Program.LogStep("QuotaSync methodB tempLS(live) OK target=" + safeTargetId);
            return snap;
        }

        private static void TrySaveRefreshedLiveVault(string vaultDir)
        {
            List<CredentialEntry> refreshed = null;
            try
            {
                refreshed = CredentialVault.ReadLiveCredentials();
                if (refreshed != null && refreshed.Count > 0 && HasUnifiedCredential(refreshed))
                {
                    CredentialVault.SaveVaultAtomic(vaultDir, refreshed);
                }
            }
            catch (Exception ex)
            {
                Program.LogStep("QuotaSync tempLS vault refresh save failed: " + ex.GetType().Name);
            }
            finally
            {
                CredentialVault.ClearEntriesInMemory(refreshed);
            }
        }

        private static bool HasUnifiedCredential(List<CredentialEntry> entries)
        {
            if (entries == null) return false;
            foreach (CredentialEntry e in entries)
            {
                if (e == null || e.Blob == null || e.Blob.Length == 0) continue;
                if (string.Equals(e.TargetName, UnifiedCredentialTarget, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        internal static string FindLanguageServerExe(string antigravityExe, bool includeRunningProcess = true)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(antigravityExe))
            {
                try
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(antigravityExe));
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string binDir = Path.Combine(Path.Combine(dir, "resources"), "bin");
                        candidates.Add(Path.Combine(binDir, "language_server.exe"));
                        candidates.Add(Path.Combine(binDir, "language_server"));
                    }
                }
                catch
                {
                }
            }
            if (includeRunningProcess)
            {
                string expectedInstallDir = "";
                if (!string.IsNullOrWhiteSpace(antigravityExe))
                {
                    try { expectedInstallDir = Path.GetDirectoryName(Path.GetFullPath(antigravityExe)) ?? ""; }
                    catch { expectedInstallDir = ""; }
                }
                try
                {
                    Process[] procs = Process.GetProcessesByName("language_server");
                    foreach (Process p in procs)
                    {
                        try
                        {
                            string modPath = (p.MainModule != null) ? p.MainModule.FileName : "";
                            if (!string.IsNullOrEmpty(modPath))
                            {
                                bool trusted = (!string.IsNullOrEmpty(expectedInstallDir) && ProcessGuard.IsInsideDirectory(modPath, expectedInstallDir))
                                    || modPath.IndexOf("\\antigravity\\resources\\", StringComparison.OrdinalIgnoreCase) >= 0;
                                if (trusted)
                                {
                                    candidates.Add(modPath);
                                }
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            try { p.Dispose(); } catch { }
                        }
                    }
                }
                catch
                {
                }
            }

            foreach (string c in candidates)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return Path.GetFullPath(c);
                }
                catch
                {
                }
            }
            return null;
        }

        internal static string GetAntigravityVersion(string antigravityExe, string languageServerExe)
        {
            string v = TryGetVersionFromFile(antigravityExe);
            if (!string.IsNullOrEmpty(v)) return v;
            v = TryGetVersionFromFile(languageServerExe);
            if (!string.IsNullOrEmpty(v)) return v;
            return "";
        }

        private static string TryGetVersionFromFile(string exePath)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    FileVersionInfo vi = FileVersionInfo.GetVersionInfo(exePath);
                    string v = vi.FileVersion;
                    if (string.IsNullOrWhiteSpace(v)) v = vi.ProductVersion;
                    if (!string.IsNullOrWhiteSpace(v))
                    {
                        Match m = VersionRegex.Match(v);
                        if (m.Success) return m.Value;
                    }
                }
            }
            catch
            {
            }
            return "";
        }

        private static QuotaSnapshot RunTempLanguageServerQuota(string lsExe, string lsVersion, out string errorMessage)
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return RunTempLanguageServerQuota(
                lsExe,
                lsVersion,
                ProfileStore.GetDefaultRootDir(),
                Path.Combine(userProfile, ".gemini"),
                25000,
                out errorMessage
            );
        }

        internal static QuotaSnapshot RunTempLanguageServerQuota(
            string lsExe,
            string lsVersion,
            string registryRoot,
            string geminiRoot,
            int readyTimeoutMs,
            out string errorMessage)
        {
            errorMessage = null;
            string csrf = Guid.NewGuid().ToString();
            string appDataName = TempAppDataPrefix + Guid.NewGuid().ToString("N").Substring(0, 10);
            string appDataDir = Path.Combine(geminiRoot, appDataName);
            int tempPid = 0;
            long tempStartTicks = 0;

            string args = "--standalone --override_ide_name antigravity --subclient_type hub" +
                          " --override_ide_version " + lsVersion +
                          " --override_user_agent_name antigravity" +
                          " --https_server_port 0 --http_server_port 0" +
                          " --app_data_dir " + appDataName +
                          " --api_server_url https://generativelanguage.googleapis.com" +
                          " --cloud_code_endpoint https://daily-cloudcode-pa.googleapis.com";

            NativeProcess.SpawnedProcess proc = null;
            int port = 0;
            var portFound = new ManualResetEventSlim(false);
            var sync = new object();
            Thread outReader = null;
            Thread errReader = null;

            try
            {
                var envOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                envOverrides["ANTIGRAVITY_SERVER_CSRF_TOKEN"] = csrf;
                envOverrides["AGY_REQUIRE_AUTHENTICATED_UI_BOOTSTRAP"] = "1";

                proc = NativeProcess.StartRedirectedWithCleanEnv(lsExe, args, Path.GetDirectoryName(lsExe), envOverrides);
                tempPid = proc.Pid;
                tempStartTicks = GetProcessStartTicks(tempPid);
                if (tempStartTicks > 0)
                {
                    RegisterTempPid(registryRoot, tempPid, tempStartTicks);
                }

                Stream outStream = proc.StandardOutput;
                Stream errStream = proc.StandardError;
                outReader = new Thread(delegate() { ReadLinesForPort(outStream, sync, ref port, portFound); });
                errReader = new Thread(delegate() { ReadLinesForPort(errStream, sync, ref port, portFound); });
                outReader.IsBackground = true;
                errReader.IsBackground = true;
                outReader.Start();
                errReader.Start();

                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < readyTimeoutMs)
                {
                    if (portFound.Wait(100)) break;
                    if (proc.HasExited) break;
                }
                int readyPort;
                lock (sync) { readyPort = port; }
                if (readyPort <= 0)
                {
                    if (proc.HasExited)
                    {
                        errorMessage = I18n.T(
                            "پردازهٔ موقت language_server پیش از آماده‌شدن بسته شد (کد خروج: " + proc.ExitCode + ").",
                            "The temporary language_server exited before becoming ready (exit code: " + proc.ExitCode + ")."
                        );
                    }
                    else
                    {
                        errorMessage = I18n.T(
                            "پردازهٔ موقت language_server در زمان مجاز آماده نشد.",
                            "The temporary language_server did not become ready in time."
                        );
                    }
                    return null;
                }

                string body;
                int status = PostLanguageServerRpc(readyPort, csrf, "{\"forceRefresh\":true}", 25000, out body);
                if (status != 200)
                {
                    errorMessage = I18n.T(
                        "پاسخ RPC سهمیه از language_server موقت ناموفق بود (HTTP " + status + "). اگر نشست این اکانت منقضی شده، یک بار به آن سوییچ و دوباره وارد شوید.",
                        "The quota RPC from the temporary language_server failed (HTTP " + status + "). If this account's session has expired, switch to it and sign in again."
                    );
                    return null;
                }
                QuotaSnapshot snap = ParseLanguageServerQuotaJson(body);
                if (snap == null || snap.Groups == null || snap.Groups.Count == 0)
                {
                    errorMessage = I18n.T(
                        "language_server موقت دادهٔ سهمیه برنگرداند؛ ممکن است نشست این اکانت منقضی شده باشد. یک بار به آن سوییچ و دوباره وارد شوید.",
                        "The temporary language_server returned no quota data; this account's session may have expired. Switch to it and sign in again."
                    );
                    return null;
                }
                return snap;
            }
            catch (Exception ex)
            {
                errorMessage = I18n.T("خطا در اجرای language_server موقت: ", "Temporary language_server failed: ") + ex.Message;
                return null;
            }
            finally
            {
                bool exited = true;
                if (proc != null)
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill();
                            if (!proc.WaitForExit(5000))
                            {
                                proc.Kill();
                                proc.WaitForExit(2000);
                            }
                        }
                        exited = proc.HasExited;
                    }
                    catch
                    {
                        try { exited = proc.HasExited; } catch { exited = false; }
                    }
                    try { proc.Dispose(); } catch { }
                }
                if (outReader != null) { try { outReader.Join(500); } catch { } }
                if (errReader != null) { try { errReader.Join(500); } catch { } }
                try { portFound.Dispose(); } catch { }
                if (exited && tempPid > 0 && tempStartTicks > 0)
                {
                    UnregisterTempPid(registryRoot, tempPid);
                }
                if (!exited)
                {
                    Program.LogStep("QuotaSync tempLS did not exit cleanly pid=" + tempPid.ToString(CultureInfo.InvariantCulture));
                }
                if (exited) CleanupTempDir(appDataDir);
            }
        }

        private static void ReadLinesForPort(Stream stream, object sync, ref int port, ManualResetEventSlim portFound)
        {
            if (stream == null) return;
            try
            {
                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 4096))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        HandleLanguageServerLine(line, sync, ref port, portFound);
                    }
                }
            }
            catch
            {
            }
        }

        private static void HandleLanguageServerLine(string line, object sync, ref int port, ManualResetEventSlim portFound)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (line.IndexOf("listening on random port", StringComparison.OrdinalIgnoreCase) < 0) return;
            lock (sync)
            {
                if (port > 0) return;
                Match m = PortLineRegex.Match(line);
                if (!m.Success) return;
                int parsed;
                if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                    try { portFound.Set(); } catch { }
                }
            }
        }

        private static void CleanupTempDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                }
                catch
                {
                }
                if (!Directory.Exists(dir)) return;
                Thread.Sleep(200);
            }
        }

        // ------------------------------------------------------------------
        // Temporary language_server PID registry (cross-process) + stale cleanup
        // ------------------------------------------------------------------

        internal static string GetTempPidRegistryPath(string rootDir)
        {
            return Path.Combine(rootDir, TempPidRegistryFileName);
        }

        private static bool WithTempPidRegistryLock(string rootDir, Action action)
        {
            string fullPath;
            try { fullPath = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant(); }
            catch { fullPath = (rootDir ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant(); }
            string mutexName = @"Local\AntigravitySwitcher.TempPid." + ComputeShortSha256Hex(fullPath);

            lock (TempPidRegistryLock)
            {
                Mutex mutex = null;
                bool acquired = false;
                try
                {
                    mutex = new Mutex(false, mutexName);
                    try
                    {
                        acquired = mutex.WaitOne(5000);
                    }
                    catch (AbandonedMutexException)
                    {
                        acquired = true;
                    }
                    if (!acquired)
                    {
                        Program.LogStep("TempPidRegistry mutex timeout");
                        return false;
                    }
                    action();
                    return true;
                }
                finally
                {
                    if (mutex != null)
                    {
                        if (acquired)
                        {
                            try { mutex.ReleaseMutex(); } catch { }
                        }
                        try { mutex.Close(); } catch { }
                    }
                }
            }
        }

        internal static void RegisterTempPid(string rootDir, int pid, long startTicks)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || pid <= 0 || startTicks <= 0) return;
            try
            {
                WithTempPidRegistryLock(rootDir, delegate
                {
                    Directory.CreateDirectory(rootDir);
                    string path = GetTempPidRegistryPath(rootDir);
                    string line = pid.ToString(CultureInfo.InvariantCulture) + "|" + startTicks.ToString(CultureInfo.InvariantCulture);
                    var lines = new List<string>();
                    if (File.Exists(path))
                    {
                        // Do NOT overwrite existing entries if reading failed transiently
                        foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                        {
                            string trimmed = raw.Trim();
                            if (trimmed.Length > 0) lines.Add(trimmed);
                        }
                    }
                    if (!lines.Contains(line)) lines.Add(line);
                    WriteLinesAtomic(path, lines);
                });
            }
            catch (Exception ex)
            {
                Program.LogStep("RegisterTempPid failed: " + ex.GetType().Name);
            }
        }

        internal static void UnregisterTempPid(string rootDir, int pid)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || pid <= 0) return;
            try
            {
                WithTempPidRegistryLock(rootDir, delegate
                {
                    string path = GetTempPidRegistryPath(rootDir);
                    if (!File.Exists(path)) return;
                    string prefix = pid.ToString(CultureInfo.InvariantCulture) + "|";
                    var keep = new List<string>();
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string trimmed = raw.Trim();
                        if (trimmed.Length == 0) continue;
                        if (trimmed.StartsWith(prefix, StringComparison.Ordinal)) continue;
                        keep.Add(trimmed);
                    }
                    if (keep.Count == 0)
                    {
                        try { File.Delete(path); } catch { }
                    }
                    else
                    {
                        WriteLinesAtomic(path, keep);
                    }
                });
            }
            catch
            {
            }
        }

        /// <summary>
        /// Loads PIDs of temporary quota language_server processes that are still alive with the
        /// same start time. Stale entries (process exited or PID reused) are ignored.
        /// </summary>
        internal static HashSet<int> LoadTempPids(string rootDir)
        {
            var result = new HashSet<int>();
            if (string.IsNullOrWhiteSpace(rootDir)) return result;
            try
            {
                WithTempPidRegistryLock(rootDir, delegate
                {
                    string path = GetTempPidRegistryPath(rootDir);
                    if (!File.Exists(path)) return;
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0) continue;
                        int sep = line.IndexOf('|');
                        if (sep <= 0) continue;
                        int pid;
                        long ticks;
                        if (!int.TryParse(line.Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) || pid <= 0) continue;
                        if (!long.TryParse(line.Substring(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                        long actual = GetProcessStartTicks(pid);
                        if (actual <= 0) continue;
                        if (ticks > 0 && Math.Abs(actual - ticks) > TimeSpan.TicksPerSecond * 2) continue;
                        result.Add(pid);
                    }
                });
            }
            catch
            {
            }
            return result;
        }

        private static void WriteLinesAtomic(string path, List<string> lines)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(tmp, lines.ToArray(), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(tmp, path, null, true);
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        /// <summary>
        /// Removes leftover %USERPROFILE%\.gemini\agy-quota-* directories from a killed run.
        /// </summary>
        public static void CleanupStaleTempDirs()
        {
            try
            {
                string geminiDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini");
                CleanupStaleQuotaTempDirs(geminiDir, DateTime.UtcNow.AddHours(-1));
            }
            catch
            {
            }
        }

        internal static int CleanupStaleQuotaTempDirs(string geminiDir, DateTime cutoffUtc)
        {
            int removed = 0;
            if (string.IsNullOrWhiteSpace(geminiDir) || !Directory.Exists(geminiDir)) return 0;
            try
            {
                foreach (string sub in Directory.GetDirectories(geminiDir, TempAppDataPrefix + "*"))
                {
                    try
                    {
                        if (Directory.GetLastWriteTimeUtc(sub) < cutoffUtc && !ProfileStore.ContainsReparsePoint(sub))
                        {
                            Directory.Delete(sub, true);
                            removed++;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return removed;
        }

        // ------------------------------------------------------------------
        // HTTP RPC + JSON parsing
        // ------------------------------------------------------------------

        internal static int PostLanguageServerRpc(int port, string csrfToken, string jsonBody, int timeoutMs, out string responseBody)
        {
            responseBody = "";
            if (port < 1 || port > 65535)
            {
                responseBody = "Invalid port.";
                return -1;
            }
            Stopwatch deadline = Stopwatch.StartNew();
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(
                    "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + QuotaRpcPath
                );
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Accept = "application/json";
                request.AllowAutoRedirect = false;
                request.Timeout = timeoutMs;
                request.ReadWriteTimeout = timeoutMs;
                request.KeepAlive = false;
                request.Proxy = null;
                try { request.ServicePoint.Expect100Continue = false; } catch { }
                request.Headers[CsrfHeaderName] = csrfToken ?? "";

                byte[] payload = Encoding.UTF8.GetBytes(jsonBody ?? "{}");
                request.ContentLength = payload.Length;
                using (Stream reqStream = request.GetRequestStream())
                {
                    reqStream.Write(payload, 0, payload.Length);
                }
                using (var resp = (HttpWebResponse)request.GetResponse())
                using (Stream respStream = resp.GetResponseStream())
                {
                    bool truncated;
                    responseBody = ReadStreamCappedUtf8(respStream, MaxRpcResponseBytes, out truncated, deadline, timeoutMs);
                    return truncated ? -1 : (int)resp.StatusCode;
                }
            }
            catch (WebException wex)
            {
                if (wex.Response != null)
                {
                    using (WebResponse rawResp = wex.Response)
                    {
                        var httpResp = rawResp as HttpWebResponse;
                        if (httpResp != null)
                        {
                            try
                            {
                                using (Stream respStream = httpResp.GetResponseStream())
                                {
                                    bool truncated;
                                    responseBody = ReadStreamCappedUtf8(respStream, MaxRpcResponseBytes, out truncated, deadline, timeoutMs);
                                }
                            }
                            catch
                            {
                            }
                            return (int)httpResp.StatusCode;
                        }
                    }
                }
                responseBody = wex.Message ?? "";
                return -1;
            }
            catch (Exception ex)
            {
                responseBody = ex.Message ?? "";
                return -1;
            }
        }

        private static string ComputeShortSha256Hex(string value)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8 && i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("X2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        internal static string ReadStreamCappedUtf8(Stream stream, int maxBytes, out bool truncated)
        {
            return ReadStreamCappedUtf8(stream, maxBytes, out truncated, null, 0);
        }

        private static string ReadStreamCappedUtf8(Stream stream, int maxBytes, out bool truncated, Stopwatch deadline, int timeoutMs)
        {
            truncated = false;
            if (stream == null || maxBytes <= 0) return "";
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                long total = 0;
                long limit = maxBytes;
                while (true)
                {
                    if (deadline != null && timeoutMs > 0 && deadline.ElapsedMilliseconds > timeoutMs)
                    {
                        truncated = true;
                        break;
                    }
                    long remainingPlusOne = (limit - total) + 1;
                    int toRead = (int)Math.Min(buffer.Length, remainingPlusOne);
                    if (toRead <= 0)
                    {
                        truncated = true;
                        break;
                    }
                    int read = stream.Read(buffer, 0, toRead);
                    if (read <= 0) break;
                    int keep = (int)Math.Min(read, limit - total);
                    if (keep > 0)
                    {
                        ms.Write(buffer, 0, keep);
                        total += keep;
                    }
                    if (read > keep)
                    {
                        truncated = true;
                        break;
                    }
                }
                byte[] raw = ms.GetBuffer();
                int len = (int)ms.Length;
                if (truncated && len > 0)
                {
                    // Avoid splitting a multi-byte UTF-8 sequence at the cap boundary
                    int trim = len;
                    while (trim > 0 && (raw[trim - 1] & 0xC0) == 0x80) trim--;
                    if (trim > 0 && (raw[trim - 1] & 0x80) != 0 && (len - trim) < 4)
                    {
                        int seqLen = 1;
                        byte lead = raw[trim - 1];
                        if ((lead & 0xE0) == 0xC0) seqLen = 2;
                        else if ((lead & 0xF0) == 0xE0) seqLen = 3;
                        else if ((lead & 0xF8) == 0xF0) seqLen = 4;
                        if ((len - (trim - 1)) < seqLen) len = trim - 1;
                    }
                }
                return Encoding.UTF8.GetString(raw, 0, len);
            }
        }

        /// <summary>
        /// Parses RetrieveUserQuotaSummary JSON returned by language_server into a QuotaSnapshot.
        /// Accepts both {"response":{"groups":[...]}} and {"groups":[...]} shapes.
        /// Returns null for invalid JSON or when no groups array exists.
        /// </summary>
        internal static QuotaSnapshot ParseLanguageServerQuotaJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return null;

                Dictionary<string, object> container = root;
                Dictionary<string, object> responseObj = GetDict(root, "response");
                if (responseObj != null) container = responseObj;

                object[] groupsArr = GetList(container, "groups");
                if (groupsArr == null) return null;

                var snapshot = new QuotaSnapshot { UpdatedAt = DateTime.UtcNow.ToString("o") };
                foreach (object gObj in groupsArr)
                {
                    var gDict = gObj as Dictionary<string, object>;
                    if (gDict == null) continue;
                    var group = new QuotaGroup
                    {
                        Name = GetString(gDict, "displayName"),
                        Description = GetString(gDict, "description")
                    };
                    object[] bucketsArr = GetList(gDict, "buckets");
                    if (bucketsArr != null)
                    {
                        foreach (object bObj in bucketsArr)
                        {
                            var bDict = bObj as Dictionary<string, object>;
                            if (bDict == null) continue;
                            string window = GetString(bDict, "window");
                            string displayName = GetString(bDict, "displayName");
                            group.Buckets.Add(new QuotaBucket
                            {
                                Id = GetString(bDict, "bucketId"),
                                Name = string.IsNullOrWhiteSpace(displayName) ? window : displayName,
                                Window = window,
                                RemainingFraction = GetDouble(bDict, "remainingFraction", -1),
                                ResetTime = GetString(bDict, "resetTime")
                            });
                        }
                    }
                    snapshot.Groups.Add(group);
                }
                return snapshot;
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // PowerShell helper
        // ------------------------------------------------------------------

        private static List<string> RunPowerShellLines(string command, int timeoutMs)
        {
            try
            {
                string utf8Cmd = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " + command;
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(utf8Cmd));
                string psExe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                string stdout;
                string stderr;
                int exit = NativeProcess.RunBoundedProcess(
                    File.Exists(psExe) ? psExe : "powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded,
                    timeoutMs,
                    1024 * 1024,
                    out stdout,
                    out stderr
                );
                if (exit != 0)
                {
                    return null;
                }
                string text = stdout ?? "";
                var list = new List<string>();
                foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    if (line.Length > 0) list.Add(line);
                }
                return list;
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // Small JSON helpers
        // ------------------------------------------------------------------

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
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) return fallback;
                return v;
            }
            return fallback;
        }
    }
}
