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
        private const int MaxCandidateAttempts = 400;
        private const int CandidateRetryBudgetMs = 15000;
        private const int AfInet = 2;
        private const int AfInet6 = 23;
        private const int TcpTableOwnerPidListener = 3;

        private static readonly Regex PortLineRegex = new Regex(
            @"listening on random port at (\d+) for HTTP",
            RegexOptions.Compiled | RegexOptions.CultureInvariant
        );
        private static readonly Regex UserDataDirRegex = new Regex(
            @"--user-data-dir\s*=\s*(?:""([^""]+)""|(\S+))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant
        );
        private static readonly Regex VersionRegex = new Regex(@"\d+(\.\d+)+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private const int MaxRpcResponseBytes = 2 * 1024 * 1024;

        private static readonly object ProcessEnvLock = new object();
        private static readonly object TempPidRegistryLock = new object();

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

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
        // Active profile: running language_server
        // ------------------------------------------------------------------

        /// <summary>
        /// Caches the WMI/PowerShell query for Antigravity.exe command lines so one fallback attempt
        /// (running-LS query + temporary LS) does not spawn PowerShell repeatedly. A null result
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
            if (cmdLine.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (cmdLine.IndexOf("--import=", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (cmdLine.IndexOf("main.mjs", StringComparison.OrdinalIgnoreCase) >= 0) return false;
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
            if (cmdLines == null) return false;
            string want = (targetEmail ?? "").Trim();
            if (want.Length == 0) return false;
            int mainCount = 0;
            foreach (string cmd in cmdLines)
            {
                if (!CommandLineIsMainAntigravityInstance(cmd)) continue;
                mainCount++;
                string dir = GetDataDirFromMainCommandLine(cmd, defaultDataDir);
                if (string.IsNullOrEmpty(dir)) return false;
                DateTime ignored;
                string email = ProfileStore.ReadLastLoginUsernameFromDir(dir, out ignored);
                if (string.IsNullOrWhiteSpace(email)) return false;
                if (!string.Equals(email.Trim(), want, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return mainCount > 0;
        }

        /// <summary>
        /// Returns the normalized data directory of the running Antigravity instance when it is
        /// signed in with the target account's e-mail; otherwise null.
        /// </summary>
        internal static string FindRunningDataDirForAccount(IEnumerable<string> cmdLines, string defaultDataDir, string targetEmail)
        {
            if (!AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, targetEmail)) return null;
            foreach (string cmd in cmdLines)
            {
                if (!CommandLineIsMainAntigravityInstance(cmd)) continue;
                string dir = GetDataDirFromMainCommandLine(cmd, defaultDataDir);
                if (!string.IsNullOrEmpty(dir)) return dir;
            }
            return null;
        }

        private static string NormalizeDir(string dir)
        {
            return Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static List<string> GetAntigravityMainCommandLines()
        {
            // Only called while Antigravity is running (fallback path). A timeout here returns null
            // ("could not verify"), which fails the fallback, so allow a little headroom for a cold
            // PowerShell/WMI start on a busy machine.
            return RunPowerShellLines(
                "Get-CimInstance Win32_Process -Filter \"Name='Antigravity.exe'\" | ForEach-Object { $_.CommandLine }",
                10000
            );
        }

        internal static int[] GetListeningPortsForPid(int pid)
        {
            // Enumerate TCP listeners via iphlpapi (fast, no PowerShell spawn — Get-NetTCPConnection
            // alone can take 5-10s and used to hit the 6s helper timeout under load).
            var ports = new List<int>();
            if (pid <= 0) return ports.ToArray();
            try { CollectListeningPorts(pid, AfInet, 24, 8, 20, ports); } catch { }
            try { CollectListeningPorts(pid, AfInet6, 56, 20, 52, ports); } catch { }
            return ports.ToArray();
        }

        private static void CollectListeningPorts(int pid, int addressFamily, int rowSize, int portOffset, int pidOffset, List<int> ports)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, addressFamily, TcpTableOwnerPidListener, 0);
            if (size <= 0) return;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                IntPtr buffer = Marshal.AllocHGlobal(size);
                try
                {
                    uint result = GetExtendedTcpTable(buffer, ref size, false, addressFamily, TcpTableOwnerPidListener, 0);
                    if (result == 122) continue; // ERROR_INSUFFICIENT_BUFFER: table grew, retry with new size
                    if (result != 0) return;
                    int count = Marshal.ReadInt32(buffer);
                    IntPtr row = IntPtr.Add(buffer, 4);
                    for (int i = 0; i < count; i++, row = IntPtr.Add(row, rowSize))
                    {
                        if (Marshal.ReadInt32(row, pidOffset) != pid) continue;
                        int rawPort = Marshal.ReadInt32(row, portOffset);
                        int port = ((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF);
                        if (port > 0 && port <= 65535 && !ports.Contains(port)) ports.Add(port);
                    }
                    return;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        private static int[] GetPortsFromLanguageServerLog(ProfileStore store, ProfileItem target)
        {
            try
            {
                string logPath = GetLanguageServerLogPath(store, target);
                if (string.IsNullOrEmpty(logPath)) return new int[0];
                return ReadPortsFromLanguageServerLogFile(logPath);
            }
            catch
            {
                return new int[0];
            }
        }

        /// <summary>
        /// Reads the last "listening on random port at N for HTTP" port from a language_server log.
        /// The running language_server keeps its log open, so the file must be opened with
        /// FileShare.ReadWrite (File.ReadAllText's FileShare.Read fails with a sharing violation).
        /// </summary>
        internal static int[] ReadPortsFromLanguageServerLogFile(string logPath)
        {
            try
            {
                if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return new int[0];
                string text;
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }
                MatchCollection matches = PortLineRegex.Matches(text);
                if (matches.Count == 0) return new int[0];
                int port;
                if (int.TryParse(matches[matches.Count - 1].Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) &&
                    port > 0 && port <= 65535)
                {
                    return new int[] { port };
                }
            }
            catch
            {
            }
            return new int[0];
        }

        private static bool HasFreshLanguageServerLog(ProfileStore store, ProfileItem target)
        {
            try
            {
                string logPath = GetLanguageServerLogPath(store, target);
                if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return false;
                return (DateTime.UtcNow - File.GetLastWriteTimeUtc(logPath)).TotalMinutes <= 30;
            }
            catch
            {
                return false;
            }
        }

        private static string GetLanguageServerLogPath(ProfileStore store, ProfileItem target)
        {
            try
            {
                string dataDir = store.GetProfileDataDir(target);
                if (string.IsNullOrWhiteSpace(dataDir)) return null;
                return Path.Combine(Path.Combine(dataDir, "logs"), "language_server.log");
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Tries CSRF candidates against the given ports. The current language_server answers a wrong
        /// token with HTTP 401 and a plain "unauthorized" body, so ANY 401/403 is treated as
        /// "wrong token for this port" and the remaining candidates are tried on that port (bounded by
        /// maxCandidates and deadlineMs). Exposed internally so tests can verify the retry behavior.
        /// </summary>
        internal static bool TryQueryPortsWithCandidates(
            int[] ports,
            List<string> candidates,
            int maxCandidates,
            int deadlineMs,
            out QuotaSnapshot snap,
            out int usedPort,
            out string usedToken)
        {
            snap = null;
            usedPort = 0;
            usedToken = "";
            if (ports == null || ports.Length == 0 || candidates == null || candidates.Count == 0) return false;
            if (maxCandidates < 1) maxCandidates = 1;

            // Phase 1: try the first candidate (most likely token) on every port.
            var authFailPorts = new List<int>();
            foreach (int p in ports)
            {
                string body;
                int status = PostLanguageServerRpc(p, candidates[0], "{\"forceRefresh\":true}", 25000, out body);
                if (status == 200)
                {
                    QuotaSnapshot parsed = ParseLanguageServerQuotaJson(body);
                    if (parsed != null && parsed.Groups != null && parsed.Groups.Count > 0)
                    {
                        snap = parsed;
                        usedPort = p;
                        usedToken = candidates[0];
                        return true;
                    }
                }
                if (status == 401 || status == 403)
                {
                    if (!authFailPorts.Contains(p)) authFailPorts.Add(p);
                }
            }
            if (authFailPorts.Count == 0) return false;

            // Phase 2: brute-force the remaining candidates on the ports that answered 401/403,
            // preferring the first such port (the profile's logged port is placed first by the caller).
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, deadlineMs));
            int limit = Math.Min(candidates.Count, maxCandidates);
            foreach (int p in authFailPorts)
            {
                for (int i = 1; i < limit; i++)
                {
                    if (DateTime.UtcNow >= deadline) return false;
                    string body;
                    int status = PostLanguageServerRpc(p, candidates[i], "{\"forceRefresh\":true}", 25000, out body);
                    if (status == -1) break; // port no longer accepting connections
                    if (status != 200) continue;
                    QuotaSnapshot parsed = ParseLanguageServerQuotaJson(body);
                    if (parsed != null && parsed.Groups != null && parsed.Groups.Count > 0)
                    {
                        snap = parsed;
                        usedPort = p;
                        usedToken = candidates[i];
                        return true;
                    }
                }
            }
            return false;
        }

        private static int[] OrderPortsWithFirst(int[] ports, int first)
        {
            var list = new List<int>();
            if (first > 0 && Array.IndexOf(ports, first) >= 0) list.Add(first);
            foreach (int p in ports)
            {
                if (!list.Contains(p)) list.Add(p);
            }
            return list.ToArray();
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
                string noSessionError = null;
                string defaultDataDir = ProfileStore.GetDefaultAntigravityDataDir();
                if (isActiveNow)
                {
                    RunningStatus runningNow = !string.IsNullOrEmpty(exe) ? ProcessGuard.CheckRunning(exe) : new RunningStatus();
                    if (!runningNow.IsRunning)
                    {
                        liveSessionIsTarget = true;
                    }
                    else
                    {
                        List<string> cmdLines = probe.Get();
                        bool? runningUses = DoesRunningAntigravityUseProfile(store, latestTarget, cmdLines);
                        if (runningUses.HasValue && runningUses.Value)
                        {
                            liveSessionIsTarget = true;
                        }
                        else if (runningUses.HasValue && !runningUses.Value)
                        {
                            if (AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, latestTarget.AccountEmail))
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
                            if (AllRunningInstancesSignedInAs(cmdLines, defaultDataDir, latestTarget.AccountEmail))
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
                    if (!string.IsNullOrWhiteSpace(latestTarget.AccountEmail))
                    {
                        RunningStatus runningNow = !string.IsNullOrEmpty(exe) ? ProcessGuard.CheckRunning(exe) : new RunningStatus();
                        if (runningNow.IsRunning && AllRunningInstancesSignedInAs(probe.Get(), defaultDataDir, latestTarget.AccountEmail))
                        {
                            liveSessionIsTarget = true;
                            Program.LogStep("QuotaSync tempLS live same-account target=" + safeTargetId);
                        }
                    }
                }

                if (liveSessionIsTarget)
                {
                    return RunTempLanguageServerWithLiveCredentials(safeTargetId, targetVaultDir, lsExe, lsVersion, out errorMessage);
                }

                if (!hasVault)
                {
                    errorMessage = noSessionError;
                    return null;
                }

                string vaultDir = targetVaultDir;
                QuotaService.QuotaFetchFunc fetch = delegate(out string fetchErr)
                {
                    fetchErr = null;
                    List<CredentialEntry> liveNow = CredentialVault.ReadLiveCredentials();
                    bool hasUnified = HasUnifiedCredential(liveNow);
                    CredentialVault.ClearEntriesInMemory(liveNow);
                    if (!hasUnified)
                    {
                        fetchErr = I18n.T(
                            "نشست ذخیره‌شدهٔ این اکانت اعتبارنامهٔ یکپارچه (unified) ندارد؛ برای روش جایگزین یک بار به آن سوییچ و وارد شوید.",
                            "This account's saved session has no unified credential; switch to it and sign in once to use the fallback method."
                        );
                        return null;
                    }

                    Program.LogStep("QuotaSync methodB tempLS START target=" + safeTargetId);
                    QuotaSnapshot snap = RunTempLanguageServerQuota(lsExe, lsVersion, out fetchErr);
                    if (snap != null)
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

        private static QuotaSnapshot RunTempLanguageServerWithLiveCredentials(string safeTargetId, string vaultDir, string lsExe, string lsVersion, out string errorMessage)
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
            TrySaveRefreshedLiveVault(vaultDir);
            Program.LogStep("QuotaSync methodB tempLS(live) OK target=" + safeTargetId);
            return snap;
        }

        private static void TrySaveRefreshedLiveVault(string vaultDir)
        {
            try
            {
                List<CredentialEntry> refreshed = CredentialVault.ReadLiveCredentials();
                if (refreshed != null && refreshed.Count > 0)
                {
                    CredentialVault.SaveVaultAtomic(vaultDir, refreshed);
                }
                CredentialVault.ClearEntriesInMemory(refreshed);
            }
            catch (Exception ex)
            {
                Program.LogStep("QuotaSync tempLS vault refresh save failed: " + ex.GetType().Name);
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
                try
                {
                    Process[] procs = Process.GetProcessesByName("language_server");
                    foreach (Process p in procs)
                    {
                        try
                        {
                            if (p.MainModule != null && !string.IsNullOrEmpty(p.MainModule.FileName))
                            {
                                candidates.Add(p.MainModule.FileName);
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
            errorMessage = null;
            string csrf = Guid.NewGuid().ToString();
            string appDataName = TempAppDataPrefix + Guid.NewGuid().ToString("N").Substring(0, 10);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appDataDir = Path.Combine(Path.Combine(userProfile, ".gemini"), appDataName);
            string registryRoot = ProfileStore.GetDefaultRootDir();
            int tempPid = 0;
            long tempStartTicks = 0;

            string args = "--standalone --override_ide_name antigravity --subclient_type hub" +
                          " --override_ide_version " + lsVersion +
                          " --override_user_agent_name antigravity" +
                          " --https_server_port 0 --http_server_port 0" +
                          " --app_data_dir " + appDataName +
                          " --api_server_url https://generativelanguage.googleapis.com" +
                          " --cloud_code_endpoint https://daily-cloudcode-pa.googleapis.com";

            Process proc = null;
            int port = 0;
            var portFound = new ManualResetEventSlim(false);
            var sync = new object();

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = lsExe,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(lsExe),
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                proc = new Process { StartInfo = psi };
                proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e == null || e.Data == null) return;
                    HandleLanguageServerLine(e.Data, sync, ref port, portFound);
                };
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e == null || e.Data == null) return;
                    HandleLanguageServerLine(e.Data, sync, ref port, portFound);
                };

                if (!StartProcessWithQuotaEnv(proc, csrf))
                {
                    errorMessage = I18n.T("اجرای پردازهٔ موقت language_server ممکن نشد.", "Could not start the temporary language_server process.");
                    return null;
                }
                tempPid = proc.Id;
                tempStartTicks = GetProcessStartTicks(tempPid);
                RegisterTempPid(registryRoot, tempPid, tempStartTicks);
                try { proc.StandardInput.Close(); } catch { }
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                DateTime deadline = DateTime.UtcNow.AddSeconds(25);
                while (DateTime.UtcNow < deadline)
                {
                    if (portFound.Wait(100)) break;
                    if (proc.HasExited) break;
                }
                if (port <= 0)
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
                int status = PostLanguageServerRpc(port, csrf, "{\"forceRefresh\":true}", 25000, out body);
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
                                try { proc.Kill(); } catch { }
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
                if (tempPid > 0)
                {
                    UnregisterTempPid(registryRoot, tempPid);
                }
                if (!exited)
                {
                    Program.LogStep("QuotaSync tempLS did not exit cleanly pid=" + tempPid.ToString(CultureInfo.InvariantCulture));
                }
                CleanupTempDir(appDataDir);
            }
        }

        /// <summary>
        /// Starts proc after adding the quota CSRF environment variables. ProcessStartInfo.EnvironmentVariables
        /// is a case-insensitive StringDictionary built from the current environment and throws
        /// "Item has already been added" when the parent has case-duplicate variables (e.g. HTTPS_PROXY and
        /// https_proxy, common with proxy tools / Git Bash). Duplicates are removed temporarily and restored
        /// right after the child process has been created.
        /// </summary>
        private static bool StartProcessWithQuotaEnv(Process proc, string csrf)
        {
            lock (ProcessEnvLock)
            {
                var removed = new List<KeyValuePair<string, string>>();
                try
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
                    {
                        string key = entry.Key as string;
                        if (string.IsNullOrEmpty(key)) continue;
                        if (seen.Add(key)) continue;
                        string val = entry.Value == null ? "" : Convert.ToString(entry.Value, CultureInfo.InvariantCulture);
                        removed.Add(new KeyValuePair<string, string>(key, val));
                        try { Environment.SetEnvironmentVariable(key, null); } catch { }
                    }
                    proc.StartInfo.EnvironmentVariables["ANTIGRAVITY_SERVER_CSRF_TOKEN"] = csrf;
                    proc.StartInfo.EnvironmentVariables["AGY_REQUIRE_AUTHENTICATED_UI_BOOTSTRAP"] = "1";
                    return proc.Start();
                }
                finally
                {
                    for (int i = removed.Count - 1; i >= 0; i--)
                    {
                        try { Environment.SetEnvironmentVariable(removed[i].Key, removed[i].Value); } catch { }
                    }
                }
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

        private static void WithTempPidRegistryLock(string rootDir, Action action)
        {
            string fullPath;
            try { fullPath = Path.GetFullPath(rootDir).ToLowerInvariant(); }
            catch { fullPath = (rootDir ?? "").ToLowerInvariant(); }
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
                    if (acquired) action();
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
            if (string.IsNullOrWhiteSpace(rootDir) || pid <= 0) return;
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
                        try
                        {
                            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                            {
                                string trimmed = raw.Trim();
                                if (trimmed.Length > 0) lines.Add(trimmed);
                            }
                        }
                        catch
                        {
                        }
                    }
                    if (!lines.Contains(line)) lines.Add(line);
                    WriteLinesAtomic(path, lines);
                });
            }
            catch
            {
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
                        if (Directory.GetLastWriteTimeUtc(sub) < cutoffUtc)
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
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(
                    "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + QuotaRpcPath
                );
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Accept = "application/json";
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
                    responseBody = ReadStreamCappedUtf8(respStream, MaxRpcResponseBytes, out truncated);
                    return truncated ? -1 : (int)resp.StatusCode;
                }
            }
            catch (WebException wex)
            {
                var httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null)
                {
                    try
                    {
                        using (Stream respStream = httpResp.GetResponseStream())
                        {
                            bool truncated;
                            responseBody = ReadStreamCappedUtf8(respStream, MaxRpcResponseBytes, out truncated);
                        }
                    }
                    catch
                    {
                    }
                    int code = (int)httpResp.StatusCode;
                    try { httpResp.Close(); } catch { }
                    return code;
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
            truncated = false;
            if (stream == null) return "";
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int total = 0;
                while (true)
                {
                    int toRead = Math.Min(buffer.Length, (maxBytes + 1) - total);
                    if (toRead <= 0)
                    {
                        truncated = true;
                        break;
                    }
                    int read = stream.Read(buffer, 0, toRead);
                    if (read <= 0) break;
                    int keep = Math.Min(read, maxBytes - total);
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
                return Encoding.UTF8.GetString(ms.ToArray());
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
        // Process memory scan for the per-launch CSRF token (UUID v4)
        // ------------------------------------------------------------------

        internal static List<string> ExtractUuidV4Candidates(byte[] buffer)
        {
            if (buffer == null) return new List<string>();
            return ExtractUuidV4Candidates(buffer, buffer.Length);
        }

        private static List<string> ExtractUuidV4Candidates(byte[] buffer, int length)
        {
            var list = new List<string>();
            if (buffer == null || length < 36) return list;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ScanUuidV4Candidates(buffer, length, seen, null, list);
            return list;
        }

        /// <summary>
        /// Test seam: returns UUID v4 candidates ordered with UUIDs that appear near a "csrf"
        /// string first (the real token is referenced by CSRF-related code), then the rest.
        /// </summary>
        internal static List<string> ExtractUuidV4CandidatesPrioritized(byte[] buffer)
        {
            var result = new List<string>();
            if (buffer == null || buffer.Length < 36) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var priority = new List<string>();
            var normal = new List<string>();
            ScanUuidV4Candidates(buffer, buffer.Length, seen, priority, normal);
            result.AddRange(priority);
            result.AddRange(normal);
            return result;
        }

        private static void ScanUuidV4Candidates(byte[] buffer, int length, HashSet<string> seen, List<string> priority, List<string> normal)
        {
            if (buffer == null || length < 36) return;
            var sb = new StringBuilder(36);
            int limit = length - 36;
            for (int i = 0; i <= limit; i++)
            {
                if (!IsUuidV4At(buffer, i)) continue;
                sb.Length = 0;
                for (int j = 0; j < 36; j++) sb.Append((char)buffer[i + j]);
                string u = sb.ToString().ToLowerInvariant();
                if (seen != null && !seen.Add(u)) continue;
                if (priority != null && ContainsCsrfNear(buffer, length, i)) priority.Add(u);
                else normal.Add(u);
            }
        }

        private static bool ContainsCsrfNear(byte[] data, int length, int uuidStart)
        {
            int from = Math.Max(0, uuidStart - 256);
            int to = Math.Min(length - 4, uuidStart + 36 + 256);
            for (int i = from; i <= to; i++)
            {
                if ((data[i] == 'c' || data[i] == 'C') &&
                    (data[i + 1] == 's' || data[i + 1] == 'S') &&
                    (data[i + 2] == 'r' || data[i + 2] == 'R') &&
                    (data[i + 3] == 'f' || data[i + 3] == 'F'))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsUuidV4At(byte[] b, int i)
        {
            if (b[i + 8] != '-' || b[i + 13] != '-' || b[i + 18] != '-' || b[i + 23] != '-') return false;
            if (b[i + 14] != '4') return false;
            byte variant = b[i + 19];
            if (!(variant == '8' || variant == '9' || variant == 'a' || variant == 'b' || variant == 'A' || variant == 'B')) return false;
            for (int j = 0; j < 36; j++)
            {
                if (j == 8 || j == 13 || j == 18 || j == 23) continue;
                if (!IsHexByte(b[i + j])) return false;
            }
            return true;
        }

        private static bool IsHexByte(byte c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        // ------------------------------------------------------------------
        // PowerShell helper
        // ------------------------------------------------------------------

        private static List<string> RunPowerShellLines(string command, int timeoutMs)
        {
            try
            {
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var proc = Process.Start(psi))
                {
                    if (proc == null) return null;
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(); } catch { }
                        return null;
                    }
                    if (!outTask.Wait(1500)) return null;
                    try { errTask.Wait(500); } catch { }
                    string text = outTask.Result ?? "";
                    var list = new List<string>();
                    foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string line = raw.Trim();
                        if (line.Length > 0) list.Add(line);
                    }
                    return list;
                }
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
                return v;
            return fallback;
        }
    }
}
