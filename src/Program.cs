using System;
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
        private const long MaxLogBytes = 256 * 1024;

        public static void LogStep(string step)
        {
            Mutex logMutex = null;
            bool acquired = false;
            try
            {
                logMutex = new Mutex(false, LogMutexName);
                try { acquired = logMutex.WaitOne(500); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return;

                string dir = ProfileStore.GetDefaultRootDir();
                Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "switch.log");
                if (File.Exists(logPath) && new FileInfo(logPath).Length >= MaxLogBytes)
                {
                    string oldPath = logPath + ".old";
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                    File.Move(logPath, oldPath);
                }
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [pid=" + System.Diagnostics.Process.GetCurrentProcess().Id + "] " + step + Environment.NewLine;
                File.AppendAllText(logPath, line, System.Text.Encoding.UTF8);
            }
            catch
            {
            }
            finally
            {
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
                    Console.WriteLine(GetAppVersion());
                    return 0;
                }

                if (earlyCmd == "--help" || earlyCmd == "-h")
                {
                    AttachConsole(-1);
                    PrintUsage();
                    return 0;
                }

                if (earlyCmd == "--install-plugin")
                {
                    AttachConsole(-1);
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
            string warning;
            SwitcherConfig config = store.Load(out warning);
            store.RefreshAccountEmails(config);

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

                if (cmd == "--sync-quota")
                {
                    AttachConsole(-1);
                    string targetId = args.Length >= 2 ? args[1].Trim() : config.ActiveProfileId;
                    ProfileItem target = store.FindById(config, targetId);
                    if (target == null)
                    {
                        Console.WriteLine("ERROR: profile not found: " + targetId);
                        return 1;
                    }
                    string error;
                    QuotaSnapshot snap = QuotaService.FetchQuotaForProfile(store, config, target, out error);
                    if (snap == null)
                    {
                        Console.WriteLine("ERROR: " + (error ?? "Unknown error"));
                        return 1;
                    }
                    target.Quota = snap;
                    store.SaveAtomic(config);
                    Console.WriteLine(target.Id + "\t" + QuotaService.FormatShortSummary(snap));
                    return 0;
                }

                if (cmd == "--sync-all")
                {
                    AttachConsole(-1);
                    int okCount = 0;
                    foreach (ProfileItem p in config.Profiles)
                    {
                        string error;
                        QuotaSnapshot snap = QuotaService.FetchQuotaForProfile(store, config, p, out error);
                        if (snap != null)
                        {
                            p.Quota = snap;
                            store.SaveAtomic(config);
                            okCount++;
                            Console.WriteLine("OK\t" + p.Id + "\t" + QuotaService.FormatShortSummary(snap));
                        }
                        else
                        {
                            Console.WriteLine("SKIP\t" + p.Id + "\t" + (error ?? ""));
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
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    string targetId = args[1].Trim();
                    string error;
                    bool ok = PerformSwitch(store, config, targetId, false, out error, null);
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
            Console.WriteLine("  --version, -v              Print app version");
            Console.WriteLine("  --help, -h                 Show this help message");
            Console.WriteLine("  --list                     List saved profiles");
            Console.WriteLine("  --status                   Show Antigravity running status and active profile");
            Console.WriteLine("  --sync-quota [profile-id]  Refresh quota for one profile");
            Console.WriteLine("  --sync-all                 Refresh quota for all profiles");
            Console.WriteLine("  --switch <profile-id>      Safely switch to a profile");
            Console.WriteLine("  --tray                     Start minimized in the System Tray");
            Console.WriteLine("  --install-plugin           Install optional Antigravity shortcut plugin");
            Console.WriteLine("  --uninstall-plugin         Remove optional Antigravity shortcut plugin");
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
            Func<string, string, ModernDialogKind, string, string, bool, bool> confirmPrompt = null)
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
            RunningStatus preCheck = ProcessGuard.CheckRunning(exe);
            if (preCheck.IsRunning && !silentPrompts)
            {
                string displayLabel = config.PrivacyMode && !string.IsNullOrWhiteSpace(target.AccountEmail)
                    ? Theme.MaskEmail(target.AccountEmail)
                    : target.DisplayName;

                string promptTitle = alreadyActive
                    ? I18n.T("اجرای مجدد اکانت فعال", "Relaunch Active Account")
                    : I18n.T("بستن امن Antigravity", "Safe Restart Required");
                string promptBody = alreadyActive
                    ? I18n.T(
                        "اکانت \u200E" + displayLabel + "\u200E هم‌اکنون فعال است.\n\nآیا مایلید Antigravity به‌صورت امن بسته و دوباره با همین اکانت اجرا شود؟",
                        "\"" + displayLabel + "\" is already the active account.\n\nClose Antigravity safely and relaunch it with this account?"
                    )
                    : I18n.T(
                        "برای جلوگیری از تداخل در سابقهٔ چت‌های مشترک، ابتدا باید \u200EAntigravity\u200E به‌صورت کامل بسته شود.\n\nآیا الان به‌صورت امن بسته شود و با اکانت زیر اجرا شود؟\n\u200E" + displayLabel,
                        "To avoid conflicts with shared chat history (.gemini), Antigravity must close completely first.\n\nClose it safely now and launch \"" + displayLabel + "\"?"
                    );
                string okLabel = alreadyActive
                    ? I18n.T("بستن و اجرای مجدد", "Restart")
                    : I18n.T("بستن و سوییچ", "Close & Switch");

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
                    if (running.IsRunning)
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
                                CredentialVault.ApplyLiveCredentials(targetCreds);
                                credentialsModified = true;
                            }

                            config.ActiveProfileId = target.Id;
                            target.LastUsedAt = DateTime.UtcNow.ToString("o");
                            store.SaveAtomic(config);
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
                                }
                                catch (Exception rbEx)
                                {
                                    rollbackOk = false;
                                    LogStep("ROLLBACK credentials FAILED: " + rbEx.GetType().Name + ": " + rbEx.Message);
                                }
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

                // Lock is released BEFORE showing the Force Close confirmation dialog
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
