using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AntigravitySwitcher
{
    internal static class Program
    {
        public static string GetAppVersion()
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (ver == null) return "1.0.0";
            return ver.Major + "." + ver.Minor + "." + ver.Build;
        }

        public const string ShowWindowEventName = "Local\\AntigravitySwitcher.ShowWindow";
        private const string LogMutexName = "Local\\AntigravitySwitcher.LogLock";
        private const string SwitchJournalFileName = "switch.pending.dpapi";
        private const long MaxLogBytes = 256 * 1024;
        private static readonly int CurrentPid = GetCurrentPidSafe();
        internal static string LogDirectoryOverride { get; set; }

        private static int GetCurrentPidSafe()
        {
            using (System.Diagnostics.Process self = System.Diagnostics.Process.GetCurrentProcess())
            {
                return self.Id;
            }
        }

        private static void EnsureUtf8Console()
        {
            try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch { }
        }

        internal static string GetSwitchJournalPath(ProfileStore store)
        {
            return Path.Combine(store.RootDir, SwitchJournalFileName);
        }

        internal static bool HasPendingSwitchJournal(ProfileStore store)
        {
            return store != null && File.Exists(GetSwitchJournalPath(store));
        }

        internal static bool RecoverPendingSwitch(ProfileStore store)
        {
            if (store == null || !HasPendingSwitchJournal(store)) return false;
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 5000))
            {
                if (lockHandle == null) return false;
                return RecoverPendingSwitchUnderLock(store);
            }
        }

        internal static bool RecoverPendingSwitchUnderLock(ProfileStore store)
        {
            string journalPath = GetSwitchJournalPath(store);
            if (!File.Exists(journalPath)) return false;
            System.Collections.Generic.List<CredentialEntry> entries = null;
            try
            {
                entries = CredentialVault.LoadSnapshotFile(journalPath);
                CredentialVault.ApplyLiveCredentials(entries);
                for (int attempt = 0; attempt < 4 && File.Exists(journalPath); attempt++)
                {
                    try { File.Delete(journalPath); break; }
                    catch (IOException) { if (attempt < 3) Thread.Sleep(50 * (attempt + 1)); }
                    catch (UnauthorizedAccessException) { if (attempt < 3) Thread.Sleep(50 * (attempt + 1)); }
                }
                if (File.Exists(journalPath))
                {
                    LogStep("SwitchJournal RECOVERY FAILED: could not delete journal");
                    return false;
                }
                LogStep("SwitchJournal RECOVERED from pending journal");
                return true;
            }
            catch (Exception ex)
            {
                LogStep("SwitchJournal RECOVERY FAILED: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
            finally
            {
                CredentialVault.ClearEntriesInMemory(entries);
            }
        }

        public static void LogStep(string step)
        {
            Mutex logMutex = null;
            bool acquired = false;
            FileStream lockFileStream = null;
            string lockFilePath = null;
            string lockToken = null;
            try
            {
                string dir = string.IsNullOrWhiteSpace(LogDirectoryOverride)
                    ? ProfileStore.GetDefaultRootDir()
                    : LogDirectoryOverride;
                Directory.CreateDirectory(dir);

                if (string.IsNullOrWhiteSpace(LogDirectoryOverride))
                {
                    logMutex = new Mutex(false, LogMutexName);
                    try { acquired = logMutex.WaitOne(500); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) return;
                }

                // Coordinate with Node.js MCP plugin via shared switch.log.lock (token-owned, clears stale >5s lock)
                lockFilePath = Path.Combine(dir, "switch.log.lock");
                lockToken = CurrentPid + "|" + Guid.NewGuid().ToString("N");
                int attempts = 0;
                while (attempts < 8 && lockFileStream == null)
                {
                    try
                    {
                        lockFileStream = new FileStream(lockFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        byte[] tokBytes = System.Text.Encoding.UTF8.GetBytes(lockToken);
                        lockFileStream.Write(tokBytes, 0, tokBytes.Length);
                        lockFileStream.Flush();
                    }
                    catch (IOException)
                    {
                        attempts++;
                        try
                        {
                            if (File.Exists(lockFilePath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(lockFilePath)).TotalMilliseconds > 5000)
                            {
                                File.Delete(lockFilePath);
                            }
                        }
                        catch { }
                        Thread.Sleep(25);
                    }
                }

                string logPath = Path.Combine(dir, "switch.log");
                if (lockFileStream != null && File.Exists(logPath) && new FileInfo(logPath).Length >= MaxLogBytes)
                {
                    string oldPath = logPath + ".old";
                    string tmpOld = logPath + ".rot." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.Move(logPath, tmpOld);
                        if (File.Exists(oldPath)) File.Replace(tmpOld, oldPath, null, true);
                        else File.Move(tmpOld, oldPath);
                    }
                    catch
                    {
                        try { if (File.Exists(tmpOld) && !File.Exists(logPath)) File.Move(tmpOld, logPath); } catch { }
                    }
                }
                string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) +
                    " [pid=" + CurrentPid + "] " + step + Environment.NewLine;
                if (lockFileStream != null)
                {
                    File.AppendAllText(logPath, line, System.Text.Encoding.UTF8);
                }
                else
                {
                    // Last-resort direct append without rotating
                    for (int a = 0; a < 2; a++)
                    {
                        try { File.AppendAllText(logPath, line, System.Text.Encoding.UTF8); break; }
                        catch (IOException) { Thread.Sleep(15); }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (lockFileStream != null)
                {
                    try { lockFileStream.Dispose(); } catch { }
                    try
                    {
                        if (!string.IsNullOrEmpty(lockFilePath) && File.Exists(lockFilePath))
                        {
                            string existing = File.ReadAllText(lockFilePath, System.Text.Encoding.UTF8);
                            if (string.Equals(existing, lockToken, StringComparison.Ordinal))
                            {
                                File.Delete(lockFilePath);
                            }
                        }
                    }
                    catch { }
                }
                if (acquired && logMutex != null)
                {
                    try { logMutex.ReleaseMutex(); } catch { }
                }
                if (logMutex != null)
                {
                    try { logMutex.Dispose(); } catch { }
                }
            }
        }

        internal static bool MergeQuotaSnapshot(ProfileStore store, string targetId, QuotaSnapshot snap, out string errorMessage)
        {
            errorMessage = null;
            if (store == null || string.IsNullOrWhiteSpace(targetId) || snap == null)
            {
                errorMessage = I18n.T("اطلاعات سهمیه نامعتبر است.", "Invalid quota update.");
                return false;
            }
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 5000))
            {
                if (lockHandle == null)
                {
                    errorMessage = I18n.T(
                        "یک عملیات دیگر در حال انجام است. ذخیرهٔ سهمیه لغو شد.",
                        "Another operation is currently in progress. Quota save was skipped."
                    );
                    return false;
                }
                SwitcherConfig latest = store.TryReloadExisting();
                if (latest == null)
                {
                    errorMessage = I18n.T("فایل تنظیمات برای ذخیرهٔ سهمیه قابل خواندن نبود.", "Could not reload config to save quota.");
                    return false;
                }
                ProfileItem target = store.FindById(latest, targetId);
                if (target == null)
                {
                    errorMessage = I18n.T("پروفایل انتخاب‌شده پیدا نشد: ", "Selected profile not found: ") + targetId;
                    return false;
                }
                target.Quota = snap;
                store.SaveAtomic(latest);
                return true;
            }
        }

        internal static bool UpdateLanguageAtomic(ProfileStore store, string language, out string errorMessage)
        {
            errorMessage = null;
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 5000))
            {
                if (lockHandle == null)
                {
                    errorMessage = I18n.T(
                        "یک عملیات دیگر در حال انجام است. چند ثانیه بعد دوباره تلاش کنید.",
                        "Another operation is currently in progress. Please try again shortly."
                    );
                    return false;
                }
                SwitcherConfig latest = store.TryReloadExisting();
                if (latest == null)
                {
                    errorMessage = I18n.T("فایل تنظیمات قابل خواندن نبود.", "Could not read profiles.json.");
                    return false;
                }
                latest.Language = I18n.Normalize(language);
                store.SaveAtomic(latest);
                return true;
            }
        }

        private static string OneLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        private static int Main(string[] args)
        {
            // Pure side-effect-free CLI commands run BEFORE touching profiles.json on disk
            if (args != null && args.Length > 0)
            {
                string earlyCmd = args[0].Trim().ToLowerInvariant();
                if (earlyCmd == "--version" || earlyCmd == "-v")
                {
                    AttachConsole(-1);
                    EnsureUtf8Console();
                    Console.WriteLine(GetAppVersion());
                    return 0;
                }

                if (earlyCmd == "--help" || earlyCmd == "-h")
                {
                    AttachConsole(-1);
                    EnsureUtf8Console();
                    PrintUsage();
                    return 0;
                }

                if (earlyCmd == "--install-plugin")
                {
                    AttachConsole(-1);
                    EnsureUtf8Console();
                    try
                    {
                        PluginInstaller.Install(Application.ExecutablePath);
                        Console.WriteLine("OK\t" + PluginInstaller.GetPluginDir());
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("ERROR: " + ex.Message);
                        return 1;
                    }
                }

                if (earlyCmd == "--uninstall-plugin")
                {
                    AttachConsole(-1);
                    EnsureUtf8Console();
                    try
                    {
                        PluginInstaller.Uninstall();
                        Console.WriteLine("OK");
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("ERROR: " + ex.Message);
                        return 1;
                    }
                }
            }

            var store = new ProfileStore();
            string startupCmd = (args != null && args.Length > 0) ? args[0].Trim().ToLowerInvariant() : "";
            bool isReadOnlyCli = startupCmd == "--list" || startupCmd == "--status";
            string warning;
            SwitcherConfig config;
            if (isReadOnlyCli)
            {
                config = store.LoadReadOnly(out warning);
            }
            else
            {
                RecoverPendingSwitch(store);
                QuotaService.RecoverPendingQuotaSwap(store);
                using (FileLockHandle initLock = ProcessGuard.AcquireLock(store.LockPath, 5000))
                {
                    config = initLock != null ? store.Load(out warning) : store.LoadReadOnly(out warning);
                }
            }

            if (args != null && args.Length > 0)
            {
                AttachConsole(-1);
                EnsureUtf8Console();
            }

            Theme.EnsureFontsLoaded();
            I18n.SetLanguage(config.Language);
            Theme.ApplyMode(config.ThemeMode);

            if (args != null && args.Length > 0)
            {
                string cmd = args[0].Trim().ToLowerInvariant();
                if (cmd == "--list")
                {
                    AttachConsole(-1);
                    foreach (ProfileItem p in config.Profiles)
                    {
                        if (p == null) continue;
                        bool active = string.Equals(p.Id, config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                        Console.WriteLine(p.Id + "\t" + p.DisplayName + "\t" + (active ? "active" : "inactive"));
                    }
                    return 0;
                }

                if (cmd == "--status")
                {
                    AttachConsole(-1);
                    string exe = Launcher.FindAntigravityExe(config.AntigravityExePath);
                    RunningStatus st = ProcessGuard.CheckRunning(exe);
                    var live = CredentialVault.ReadLiveCredentials();
                    int liveCount = live.Count;
                    CredentialVault.ClearEntriesInMemory(live);
                    Console.WriteLine("running=" + (st.IsRunning ? "true" : "false") +
                                      ";antigravity=" + st.AntigravityCount +
                                      ";language_server=" + st.LanguageServerCount +
                                      ";active=" + config.ActiveProfileId +
                                      ";live_creds=" + liveCount +
                                      ";exe=" + (exe ?? ""));
                    return 0;
                }

                if (cmd == "--set-language")
                {
                    AttachConsole(-1);
                    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                    {
                        Console.WriteLine("ERROR: --set-language requires <fa|en>.");
                        return 1;
                    }
                    string rawLang = args[1].Trim().ToLowerInvariant();
                    if (rawLang != "fa" && rawLang != "en")
                    {
                        Console.WriteLine("ERROR: Invalid language: " + args[1]);
                        return 1;
                    }
                    string langErr;
                    if (!UpdateLanguageAtomic(store, rawLang, out langErr))
                    {
                        Console.WriteLine("ERROR: " + OneLine(langErr ?? "Failed to update language."));
                        return 1;
                    }
                    Console.WriteLine("OK\t" + rawLang);
                    return 0;
                }

                if (cmd == "--sync-quota")
                {
                    AttachConsole(-1);
                    string targetId = (args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1])) ? args[1].Trim() : config.ActiveProfileId;
                    ProfileItem target = store.FindById(config, targetId);
                    if (target == null)
                    {
                        Console.WriteLine("ERROR: profile not found: " + targetId);
                        return 1;
                    }
                    string error;
                    QuotaSnapshot snap = QuotaService.FetchQuotaForProfile(store, config.ActiveProfileId, target.Id, out error);
                    if (snap == null)
                    {
                        Console.WriteLine("ERROR: " + OneLine(error ?? "Unknown error"));
                        return 1;
                    }
                    string mergeErr;
                    if (!MergeQuotaSnapshot(store, target.Id, snap, out mergeErr))
                    {
                        Console.WriteLine("ERROR: " + OneLine(mergeErr ?? "Failed to save quota"));
                        return 1;
                    }
                    Console.WriteLine(target.Id + "\t" + QuotaService.FormatShortSummary(snap));
                    return 0;
                }

                if (cmd == "--sync-all")
                {
                    AttachConsole(-1);
                    var targetIds = new System.Collections.Generic.List<string>();
                    foreach (ProfileItem p in config.Profiles)
                    {
                        if (p != null && !string.IsNullOrWhiteSpace(p.Id)) targetIds.Add(p.Id);
                    }
                    int okCount = 0;
                    foreach (string targetId in targetIds)
                    {
                        string error;
                        QuotaSnapshot snap = QuotaService.FetchQuotaForProfile(store, config.ActiveProfileId, targetId, out error);
                        if (snap != null)
                        {
                            string mergeErr;
                            if (MergeQuotaSnapshot(store, targetId, snap, out mergeErr))
                            {
                                okCount++;
                                Console.WriteLine("OK\t" + targetId + "\t" + QuotaService.FormatShortSummary(snap));
                            }
                            else
                            {
                                Console.WriteLine("SKIP\t" + targetId + "\t" + OneLine(mergeErr ?? ""));
                            }
                        }
                        else
                        {
                            Console.WriteLine("SKIP\t" + targetId + "\t" + OneLine(error ?? ""));
                        }
                    }
                    return okCount > 0 ? 0 : 1;
                }

                if (cmd == "--switch")
                {
                    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                    {
                        AttachConsole(-1);
                        Console.WriteLine("ERROR: --switch requires a <profile-id> argument.");
                        PrintUsage();
                        return 1;
                    }
                    bool fromPlugin = false;
                    if (args.Length >= 3)
                    {
                        if (args.Length == 3 && string.Equals(args[2].Trim(), "--from-plugin", StringComparison.OrdinalIgnoreCase))
                        {
                            fromPlugin = true;
                        }
                        else
                        {
                            AttachConsole(-1);
                            string badArg = args[2];
                            Console.WriteLine("ERROR: Unknown option: " + badArg);
                            PrintUsage();
                            return 1;
                        }
                    }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    string targetId = args[1].Trim();
                    string error;
                    bool ok = PerformSwitch(store, config, targetId, false, out error, null, null, fromPlugin);
                    if (!ok && !string.IsNullOrEmpty(error))
                    {
                        ModernDialog.ShowInfo(null, "Antigravity Switcher", error, ModernDialogKind.Warning);
                        return 1;
                    }
                    return 0;
                }

                if (cmd == "--tray")
                {
                    return RunGui(store, config, warning, true);
                }

                if (cmd.StartsWith("-"))
                {
                    AttachConsole(-1);
                    Console.WriteLine("ERROR: Unknown option: " + args[0]);
                    PrintUsage();
                    return 1;
                }
            }

            return RunGui(store, config, warning, false);
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Antigravity Switcher v" + GetAppVersion());
            Console.WriteLine("Usage: Antigravity Switcher.exe [option]");
            Console.WriteLine("  --version, -v                   Print app version");
            Console.WriteLine("  --help, -h                      Show this help message");
            Console.WriteLine("  --list                          List saved profiles");
            Console.WriteLine("  --status                        Show Antigravity running status and active profile");
            Console.WriteLine("  --sync-quota [profile-id]       Refresh quota for one profile");
            Console.WriteLine("  --sync-all                      Refresh quota for all profiles");
            Console.WriteLine("  --set-language <fa|en>          Update UI language safely under lock");
            Console.WriteLine("  --switch <id> [--from-plugin]   Safely switch to a profile");
            Console.WriteLine("  --tray                          Start minimized in the System Tray");
            Console.WriteLine("  --install-plugin                Install optional Antigravity shortcut plugin");
            Console.WriteLine("  --uninstall-plugin              Remove optional Antigravity shortcut plugin");
        }

        private static int RunGui(ProfileStore store, SwitcherConfig config, string warning, bool startInTray)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\AntigravitySwitcher.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    // Signal existing instance (even if hidden in System Tray) to restore its window
                    try
                    {
                        using (var showEvent = EventWaitHandle.OpenExisting(ShowWindowEventName))
                        {
                            showEvent.Set();
                            return 0;
                        }
                    }
                    catch
                    {
                    }

                    ModernDialog.ShowInfo(
                        null,
                        "Antigravity Switcher",
                        I18n.T(
                            "Antigravity Switcher هم‌اکنون در حال اجرا است (ممکن است در System Tray باشد).",
                            "Antigravity Switcher is already running (it may be minimized to the System Tray)."
                        ),
                        ModernDialogKind.Info
                    );
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                UpdateChecker.CleanupStaleTempDirs();
                try { LanguageServerQuota.CleanupStaleTempDirs(); } catch { }
                store.RefreshAccountEmailsLocked(ref config, ProfileStore.GetDefaultAntigravityDataDir(), 500);
                Application.Run(new MainForm(store, config, warning, startInTray));
                return 0;
            }
        }

        public static bool PerformSwitch(
            ProfileStore store,
            SwitcherConfig config,
            string profileId,
            bool silentPrompts,
            out string errorMessage,
            IWin32Window owner = null,
            Func<string, string, ModernDialogKind, string, string, bool, bool> confirmPrompt = null,
            bool alwaysConfirm = false)
        {
            errorMessage = null;
            Func<string, string, ModernDialogKind, string, string, bool, bool> askConfirm = confirmPrompt ??
                delegate(string title, string message, ModernDialogKind kind, string okText, string cancelText, bool danger)
                {
                    return ModernDialog.ShowConfirm(owner, title, message, kind, okText, cancelText, danger);
                };

            LogStep("PerformSwitch START target=" + profileId + " silent=" + silentPrompts + " active=" + config.ActiveProfileId);
            ProfileItem target = store.FindById(config, profileId);
            if (target == null)
            {
                LogStep("FAIL target not found");
                errorMessage = I18n.T("پروفایل انتخاب‌شده پیدا نشد: ", "Selected profile not found: ") + profileId;
                return false;
            }

            string exe = Launcher.FindAntigravityExe(config.AntigravityExePath);
            if (string.IsNullOrEmpty(exe))
            {
                LogStep("FAIL Antigravity.exe not found");
                errorMessage = I18n.T(
                    "فایل اجرایی Antigravity.exe پیدا نشد. لطفاً مسیر آن را از دکمهٔ «مسیر برنامه» انتخاب کنید.",
                    "Antigravity.exe was not found. Please select it using the \"App Path\" button."
                );
                return false;
            }

            // Prompt user OUTSIDE switcher.agylock so leaving the dialog open never stalls other operations
            bool alreadyActive = string.Equals(config.ActiveProfileId, target.Id, StringComparison.OrdinalIgnoreCase);
            bool userConfirmedClose = false;
            RunningStatus preCheck = ProcessGuard.CheckRunning(exe);
            if (!silentPrompts && (preCheck.IsRunning || alwaysConfirm))
            {
                string displayLabel = config.PrivacyMode && !string.IsNullOrWhiteSpace(target.AccountEmail)
                    ? Theme.MaskEmail(target.AccountEmail)
                    : target.DisplayName;

                string promptTitle;
                string promptBody;
                string okLabel;
                if (!preCheck.IsRunning && alwaysConfirm)
                {
                    promptTitle = I18n.T("تأیید سوییچ اکانت", "Confirm Account Switch");
                    promptBody = I18n.T(
                        "آیا اکانت Antigravity به \u200E" + displayLabel + "\u200E تغییر کند و برنامه اجرا شود؟",
                        "Switch the Antigravity account to \"" + displayLabel + "\" and launch it?"
                    );
                    okLabel = I18n.T("سوییچ و اجرا", "Switch & Launch");
                }
                else
                {
                    promptTitle = alreadyActive
                        ? I18n.T("اجرای مجدد اکانت فعال", "Relaunch Active Account")
                        : I18n.T("بستن امن Antigravity", "Safe Restart Required");
                    promptBody = alreadyActive
                        ? I18n.T(
                            "اکانت \u200E" + displayLabel + "\u200E هم‌اکنون فعال است.\n\nآیا مایلید Antigravity به‌صورت امن بسته و دوباره با همین اکانت اجرا شود؟",
                            "\"" + displayLabel + "\" is already the active account.\n\nClose Antigravity safely and relaunch it with this account?"
                        )
                        : I18n.T(
                            "برای جلوگیری از تداخل در سابقهٔ چت‌های مشترک، ابتدا باید \u200EAntigravity\u200E به‌صورت کامل بسته شود.\n\nآیا الان به‌صورت امن بسته شود و با اکانت زیر اجرا شود؟\n\u200E" + displayLabel,
                            "To avoid conflicts with shared chat history (.gemini), Antigravity must close completely first.\n\nClose it safely now and launch \"" + displayLabel + "\"?"
                        );
                    okLabel = alreadyActive
                        ? I18n.T("بستن و اجرای مجدد", "Restart")
                        : I18n.T("بستن و سوییچ", "Close & Switch");
                }

                bool confirmed = askConfirm(
                    promptTitle,
                    promptBody,
                    ModernDialogKind.Question,
                    okLabel,
                    I18n.T("انصراف", "Cancel"),
                    false
                );
                if (!confirmed)
                {
                    LogStep("User cancelled switch dialog");
                    return false;
                }
            }

            // Prompt flag: if Antigravity started between preCheck and lock acquisition, prompt before closing
            bool allowForceKill = false;
            while (true)
            {
                string pendingForceCloseErr = null;

                // Acquire cross-process lock only during actual close/swap/launch operations
                using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(store.LockPath, 5000))
                {
                    if (lockHandle == null)
                    {
                        LogStep("FAIL lock timeout");
                        errorMessage = I18n.T(
                            "یک عملیات جابه‌جایی دیگر در حال انجام است. چند ثانیه بعد دوباره تلاش کنید.",
                            "Another switch operation is currently in progress. Please try again in a few seconds."
                        );
                        return false;
                    }
                    LogStep("Lock acquired");

                    // Recover any interrupted switch or QuotaSwap before reading/saving live credentials
                    if (HasPendingSwitchJournal(store) && !RecoverPendingSwitchUnderLock(store))
                    {
                        errorMessage = I18n.T(
                            "بازیابی جابه‌جایی نیمه‌تمام قبلی ناموفق بود. لطفاً پیش از سوییچ، وضعیت اکانت فعال خود را بررسی کنید.",
                            "Failed to recover a previously interrupted switch. Please verify your active account before switching."
                        );
                        return false;
                    }
                    if (QuotaService.HasPendingJournal(store) && !QuotaService.RecoverPendingQuotaSwapUnderLock(store))
                    {
                        errorMessage = I18n.T(
                            "بازیابی نشست نیمه‌تمام قبلی ناموفق بود. لطفاً پیش از سوییچ، وضعیت اکانت فعال خود را بررسی کنید.",
                            "Failed to recover a previously interrupted quota swap. Please verify your active account before switching."
                        );
                        return false;
                    }

                    // Reload latest config under the lock so concurrent plugin/CLI edits are never overwritten
                    SwitcherConfig latest = store.TryReloadExisting();
                    if (latest != null)
                    {
                        config = latest;
                        target = store.FindById(config, profileId);
                        if (target == null)
                        {
                            errorMessage = I18n.T("پروفایل انتخاب‌شده پیدا نشد: ", "Selected profile not found: ") + profileId;
                            return false;
                        }
                    }

                    RunningStatus running = ProcessGuard.CheckRunning(exe);
                    LogStep("RunningStatus isRunning=" + running.IsRunning + " agy=" + running.AntigravityCount + " ls=" + running.LanguageServerCount);
                    if (running.IsRunning && !preCheck.IsRunning && !silentPrompts && !alwaysConfirm && !userConfirmedClose)
                    {
                        // Antigravity started after preCheck; release lock and ask user before closing
                        pendingForceCloseErr = "__NEED_CLOSE_CONFIRM__";
                    }
                    else if (running.IsRunning)
                    {
                        string closeErr;
                        LogStep(allowForceKill ? "Force closing..." : "Closing gracefully...");
                        bool closed = ProcessGuard.CloseAntigravityGracefully(exe, allowForceKill ? 2000 : 8000, allowForceKill, out closeErr);
                        LogStep("Close result=" + closed + " force=" + allowForceKill + (string.IsNullOrEmpty(closeErr) ? "" : (" err=" + closeErr)));
                        if (!closed)
                        {
                            if (!silentPrompts && !allowForceKill)
                            {
                                pendingForceCloseErr = closeErr;
                            }
                            else
                            {
                                LogStep("FAIL Antigravity stayed running");
                                errorMessage = closeErr;
                                return false;
                            }
                        }
                    }

                    if (pendingForceCloseErr == null)
                    {
                        // Atomic config + DPAPI credential vault swap with full rollback on failure
                        string previousActiveId = config.ActiveProfileId;
                        string previousLastUsed = target.LastUsedAt;
                        bool isSwitchingProfile = !string.Equals(previousActiveId, target.Id, StringComparison.OrdinalIgnoreCase);

                        System.Collections.Generic.List<CredentialEntry> liveSnapshot = null;
                        System.Collections.Generic.List<CredentialEntry> targetCreds = null;
                        bool credentialsModified = false;
                        bool switchJournalWritten = false;
                        string switchJournalPath = GetSwitchJournalPath(store);

                        try
                        {
                            string outgoingVaultDir = Path.Combine(store.ProfilesDir, ProfileStore.SanitizeProfileId(string.IsNullOrWhiteSpace(previousActiveId) ? "default" : previousActiveId));
                            string targetVaultDir = Path.Combine(store.ProfilesDir, ProfileStore.SanitizeProfileId(target.Id));

                            if (isSwitchingProfile)
                            {
                                liveSnapshot = CredentialVault.ReadLiveCredentials();
                                if (liveSnapshot.Count > 0)
                                {
                                    CredentialVault.SaveVaultAtomic(outgoingVaultDir, liveSnapshot);
                                }
                                else
                                {
                                    LogStep("Outgoing liveSnapshot empty; keeping prior vault unchanged");
                                }

                                bool recovered;
                                targetCreds = CredentialVault.LoadVault(targetVaultDir, out recovered);
                                if (recovered) LogStep("Target vault recovered from backup target=" + target.Id);

                                // Persist crash-recovery journal BEFORE mutating live Credential Manager
                                CredentialVault.SaveSnapshotFileAtomic(switchJournalPath, liveSnapshot);
                                switchJournalWritten = true;

                                credentialsModified = true;
                                CredentialVault.ApplyLiveCredentials(targetCreds);
                            }

                            config.ActiveProfileId = target.Id;
                            target.LastUsedAt = DateTime.UtcNow.ToString("o");
                            store.SaveAtomic(config);
                            if (switchJournalWritten)
                            {
                                for (int attempt = 0; attempt < 4 && File.Exists(switchJournalPath); attempt++)
                                {
                                    try { File.Delete(switchJournalPath); break; }
                                    catch (IOException) { if (attempt < 3) Thread.Sleep(50 * (attempt + 1)); }
                                    catch (UnauthorizedAccessException) { if (attempt < 3) Thread.Sleep(50 * (attempt + 1)); }
                                }
                            }
                            LogStep("Config saved active=" + target.Id + "; launching Antigravity...");

                            Launcher.LaunchProfile(exe, store, target);
                            LogStep("PerformSwitch SUCCESS");
                            return true;
                        }
                        catch (Exception ex)
                        {
                            LogStep("EXCEPTION: " + ex.GetType().Name + ": " + ex.Message);
                            bool rollbackOk = true;
                            if (credentialsModified && liveSnapshot != null)
                            {
                                try
                                {
                                    CredentialVault.ApplyLiveCredentials(liveSnapshot);
                                    LogStep("ROLLBACK credentials OK");
                                    if (switchJournalWritten)
                                    {
                                        try { if (File.Exists(switchJournalPath)) File.Delete(switchJournalPath); } catch { }
                                    }
                                }
                                catch (Exception rbEx)
                                {
                                    rollbackOk = false;
                                    LogStep("ROLLBACK credentials FAILED: " + rbEx.GetType().Name + ": " + rbEx.Message);
                                }
                            }
                            else if (switchJournalWritten)
                            {
                                try { if (File.Exists(switchJournalPath)) File.Delete(switchJournalPath); } catch { }
                            }

                            config.ActiveProfileId = previousActiveId;
                            target.LastUsedAt = previousLastUsed;
                            try
                            {
                                store.SaveAtomic(config);
                            }
                            catch (Exception cfgRbEx)
                            {
                                LogStep("ROLLBACK config SaveAtomic FAILED: " + cfgRbEx.GetType().Name + ": " + cfgRbEx.Message);
                                if (!store.RollbackFromBackup())
                                {
                                    rollbackOk = false;
                                    LogStep("ROLLBACK config backup FAILED");
                                }
                            }

                            string safeLabel = config.PrivacyMode && !string.IsNullOrWhiteSpace(target.AccountEmail)
                                ? Theme.MaskEmail(target.AccountEmail)
                                : target.DisplayName;

                            errorMessage = rollbackOk
                                ? I18n.T(
                                    "اجرای پروفایل «" + safeLabel + "» ناموفق بود و وضعیت قبلی بازیابی شد:\n",
                                    "Failed to launch profile \"" + safeLabel + "\". Previous state was restored:\n"
                                ) + ex.Message
                                : I18n.T(
                                    "اجرای پروفایل «" + safeLabel + "» ناموفق بود و بازیابی کامل وضعیت قبلی نیز با خطا مواجه شد. لطفاً پیش از ادامه وضعیت را بررسی کنید:\n",
                                    "Failed to launch profile \"" + safeLabel + "\", and rolling back the previous state also failed. Please verify your active account before continuing:\n"
                                ) + ex.Message;
                            return false;
                        }
                        finally
                        {
                            CredentialVault.ClearEntriesInMemory(liveSnapshot);
                            CredentialVault.ClearEntriesInMemory(targetCreds);
                        }
                    }
                }

                // Lock is released BEFORE showing confirmation dialogs
                if (pendingForceCloseErr == "__NEED_CLOSE_CONFIRM__")
                {
                    bool closeNow = askConfirm(
                        I18n.T("بستن امن Antigravity", "Safe Restart Required"),
                        I18n.T(
                            "برنامهٔ Antigravity هم‌زمان باز شده است. برای جابه‌جایی اکانت، ابتدا آن را می‌بندیم و سپس دوباره اجرا می‌کنیم. ادامه می‌دهید؟",
                            "Antigravity was launched in the meantime. It must be closed and restarted to switch accounts. Continue?"
                        ),
                        ModernDialogKind.Question,
                        I18n.T("بستن و سوییچ", "Close & Switch"),
                        I18n.T("انصراف", "Cancel"),
                        false
                    );
                    if (!closeNow)
                    {
                        LogStep("User cancelled late close confirm");
                        return false;
                    }
                    userConfirmedClose = true;
                    continue;
                }

                bool forceConfirmed = askConfirm(
                    I18n.T("بستن اجباری", "Force Close"),
                    pendingForceCloseErr + I18n.T(
                        "\n\nآیا مایلید پردازه‌های باقی‌ماندهٔ Antigravity به‌صورت اجباری بسته شوند؟ (تغییرات ذخیره‌نشده ممکن است از دست بروند)",
                        "\n\nForce close the remaining Antigravity processes? (Unsaved changes may be lost.)"
                    ),
                    ModernDialogKind.Warning,
                    I18n.T("بستن اجباری", "Force Close"),
                    I18n.T("انصراف", "Cancel"),
                    true
                );
                if (!forceConfirmed)
                {
                    LogStep("User cancelled force close dialog");
                    errorMessage = pendingForceCloseErr;
                    return false;
                }
                allowForceKill = true;
            }
        }
    }
}
