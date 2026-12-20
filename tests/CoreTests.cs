using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AntigravitySwitcher;

namespace AntigravitySwitcherTests
{
    internal static class CoreTests
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static int Main()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "AgySwitcherTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            try
            {
                Run("ProfileStore.DefaultAndAtomicSave", delegate { TestProfileStoreDefaultAndAtomic(tempRoot); });
                Run("ProfileStore.MissingMainRecoversFromBackup", delegate { TestProfileStoreMissingMainRecovery(tempRoot); });
                Run("ProfileStore.CorruptMainRecoversFromBackup", delegate { TestProfileStoreCorruptMainRecovery(tempRoot); });
                Run("ProfileStore.CorruptNoBackupCreatesFresh", delegate { TestProfileStoreCorruptNoBackup(tempRoot); });
                Run("ProfileStore.AddAndRemoveConstraints", delegate { TestProfileStoreAddAndRemove(tempRoot); });
                Run("ProfileStore.SanitizeAndGenerateId", TestProfileIdHelpers);
                Run("ProfileStore.RefreshAccountEmails", delegate { TestRefreshAccountEmails(tempRoot); });
                Run("ProfileStore.TryReloadExisting", delegate { TestTryReloadExisting(tempRoot); });
                Run("ProfileStore.PrettyPrintJson", TestPrettyPrintJson);

                Run("ProcessGuard.DirectoryBoundaryAndLock", delegate { TestProcessGuard(tempRoot); });
                Run("Launcher.FindPreferredExe", delegate { TestLauncher(tempRoot); });

                Run("CredentialVault.DpapiRoundTripAndZeroing", delegate { TestVaultRoundTrip(tempRoot); });
                Run("CredentialVault.BackupRecoveryAndCorruption", delegate { TestVaultBackupRecovery(tempRoot); });
                Run("CredentialVault.AllowlistDropsUnmanagedTargets", delegate { TestVaultAllowlist(tempRoot); });
                Run("CredentialVault.ApplyRejectsUnmanagedTarget", TestVaultApplyRejectsUnmanaged);

                Run("Program.PerformSwitchMissingTarget", delegate { TestPerformSwitchMissingTarget(tempRoot); });

                Run("QuotaService.StripEffortAndDeduplicate", TestQuotaModels);
                Run("QuotaService.FormatShortAndDetailed", TestQuotaFormatting);
                Run("QuotaService.SnapshotInactiveWithoutVault", delegate { TestQuotaSnapshotInactive(tempRoot); });

                Run("I18n.NormalizeAndLabels", TestI18n);
                Run("Theme.ModesMaskAndDates", TestThemeHelpers);
                Run("PluginInstaller.PathShapeAndTempLifecycle", delegate { TestPluginInstallerPathAndLifecycle(tempRoot); });
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine("Tests completed: " + _passed + " passed, " + _failed + " failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                I18n.SetLanguage("en");
                Theme.ApplyMode("dark");
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + ": " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void AssertEqual(string expected, string actual, string message)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(message + " (expected: '" + expected + "', actual: '" + actual + "')");
            }
        }

        private static string NewSubDir(string root, string name)
        {
            string p = Path.Combine(root, name);
            Directory.CreateDirectory(p);
            return p;
        }

        private static void TestProfileStoreDefaultAndAtomic(string root)
        {
            string dir = NewSubDir(root, "ps-default");
            var store = new ProfileStore(dir);
            string warning;
            SwitcherConfig cfg = store.Load(out warning);

            Assert(warning == null, "Fresh load should not warn");
            Assert(cfg != null && cfg.Profiles.Count == 1, "Fresh config should have 1 default profile");
            Assert(cfg.Profiles[0].IsDefaultSystemProfile, "First profile must be default");
            AssertEqual("default", cfg.ActiveProfileId, "Active profile must be default");
            AssertEqual("en", cfg.Language, "Default language must be en");
            Assert(File.Exists(store.ConfigPath), "profiles.json must exist");
            Assert(File.Exists(store.BackupPath), "profiles.json.bak must exist");

            cfg.Language = "fa";
            store.SaveAtomic(cfg);
            string warning2;
            SwitcherConfig reloaded = store.Load(out warning2);
            AssertEqual("fa", reloaded.Language, "Saved language should persist");
        }

        private static void TestProfileStoreMissingMainRecovery(string root)
        {
            string dir = NewSubDir(root, "ps-missing");
            var store = new ProfileStore(dir);
            string warning;
            SwitcherConfig cfg = store.Load(out warning);
            store.AddProfile(cfg, "Work", "work note", "#10B981");
            // Save a second generation so File.Replace rotates the [default, work] snapshot into .bak
            cfg.ThemeMode = "light";
            store.SaveAtomic(cfg);

            File.Delete(store.ConfigPath);
            string recWarning;
            SwitcherConfig recovered = store.Load(out recWarning);
            Assert(!string.IsNullOrEmpty(recWarning), "Recovery warning should be populated");
            Assert(store.FindById(recovered, "work") != null, "Backup should restore added profile");
            Assert(File.Exists(store.ConfigPath), "Main config file should be recreated");
        }

        private static void TestProfileStoreCorruptMainRecovery(string root)
        {
            string dir = NewSubDir(root, "ps-corrupt-bak");
            var store = new ProfileStore(dir);
            string warning;
            SwitcherConfig cfg = store.Load(out warning);
            store.AddProfile(cfg, "Personal", "", "#3B82F6");
            // Save a second generation so .bak holds the snapshot containing personal
            cfg.ThemeMode = "light";
            store.SaveAtomic(cfg);

            File.WriteAllText(store.ConfigPath, "{ invalid json !!!", Encoding.UTF8);
            string recWarning;
            SwitcherConfig recovered = store.Load(out recWarning);
            Assert(!string.IsNullOrEmpty(recWarning), "Corruption recovery warning should be populated");
            Assert(store.FindById(recovered, "personal") != null, "Backup should restore personal profile");
        }

        private static void TestProfileStoreCorruptNoBackup(string root)
        {
            string dir = NewSubDir(root, "ps-corrupt-nobak");
            Directory.CreateDirectory(dir);
            var store = new ProfileStore(dir);
            File.WriteAllText(store.ConfigPath, "<<<broken>>>", Encoding.UTF8);

            string warning;
            SwitcherConfig cfg = store.Load(out warning);
            Assert(!string.IsNullOrEmpty(warning), "Corrupt config without backup should warn");
            Assert(cfg.Profiles.Count == 1 && cfg.Profiles[0].IsDefaultSystemProfile, "Fresh default config created");

            string[] corruptFiles = Directory.GetFiles(dir, "profiles.json.corrupt.*");
            Assert(corruptFiles.Length == 1, "Corrupt config copy should be preserved");
        }

        private static void TestProfileStoreAddAndRemove(string root)
        {
            string dir = NewSubDir(root, "ps-add-remove");
            var store = new ProfileStore(dir);
            string warning;
            SwitcherConfig cfg = store.Load(out warning);

            ProfileItem p2 = store.AddBlankProfile(cfg);
            ProfileItem p3 = store.AddBlankProfile(cfg);
            Assert(p2.Id != p3.Id, "Blank profiles must have distinct IDs");
            Assert(Directory.Exists(store.GetProfileDataDir(p2)), "Profile folder must be created");

            // Refuse deleting default profile
            bool threwDefault = false;
            try { store.RemoveProfileFromList(cfg, "default", true); }
            catch (InvalidOperationException) { threwDefault = true; }
            Assert(threwDefault, "Must refuse removing default profile");

            // Refuse deleting active profile
            cfg.ActiveProfileId = p2.Id;
            store.SaveAtomic(cfg);
            bool threwActive = false;
            try { store.RemoveProfileFromList(cfg, p2.Id, true); }
            catch (InvalidOperationException) { threwActive = true; }
            Assert(threwActive, "Must refuse removing active profile");

            // Allow deleting inactive non-default profile and removing its folder
            string p3Dir = store.GetProfileDataDir(p3);
            store.RemoveProfileFromList(cfg, p3.Id, true);
            Assert(store.FindById(cfg, p3.Id) == null, "Removed profile must not remain in list");
            Assert(!Directory.Exists(p3Dir), "Removed profile folder must be deleted when requested");
        }

        private static void TestProfileIdHelpers()
        {
            AssertEqual("work-profile", ProfileStore.GenerateProfileId("  Work Profile! "), "Slug normalization failed");
            string generated = ProfileStore.GenerateProfileId("اکانت تست");
            Assert(generated.StartsWith("profile-", StringComparison.Ordinal), "Non-ASCII fallback should start with profile-");
            string longSlug = ProfileStore.GenerateProfileId(new string('a', 60));
            Assert(longSlug.Length == 32, "Generated ID must be capped at 32 chars");

            AssertEqual("acc_1-ok", ProfileStore.SanitizeProfileId("../ACC_1-ok/..\\"), "SanitizeProfileId should strip traversal chars");
            bool threw = false;
            try { ProfileStore.SanitizeProfileId("///"); }
            catch (ArgumentException) { threw = true; }
            Assert(threw, "SanitizeProfileId must reject empty result");
        }

        private static void TestRefreshAccountEmails(string root)
        {
            string dir = NewSubDir(root, "ps-emails");
            string fakeDefaultDir = NewSubDir(root, "ps-emails-default-sys");
            var store = new ProfileStore(dir);
            string warning;
            SwitcherConfig cfg = store.Load(out warning);
            ProfileItem def = cfg.Profiles[0];
            def.AccountEmail = "owner@example.com";
            def.LastUsedAt = DateTime.UtcNow.AddMinutes(-10).ToString("o");
            ProfileItem p = store.AddProfile(cfg, "Second", "", "#8B5CF6");
            string pDir = store.GetProfileDataDir(p);

            File.WriteAllText(
                Path.Combine(pDir, "app_storage.json"),
                "{\"agy.onboarding.lastLoginUsername\":\"demo.user@example.com\",\"other\":\"ignored\"}",
                Encoding.UTF8
            );

            bool changed = store.RefreshAccountEmails(cfg, fakeDefaultDir);
            Assert(changed, "RefreshAccountEmails should report change");
            AssertEqual("demo.user@example.com", p.AccountEmail, "Should read Gmail display username");

            // Invalid control characters must be ignored
            ProfileItem pBad = store.AddProfile(cfg, "Bad", "", "#EF4444");
            File.WriteAllText(
                Path.Combine(store.GetProfileDataDir(pBad), "app_storage.json"),
                "{\"agy.onboarding.lastLoginUsername\":\"line1\\nline2\"}",
                Encoding.UTF8
            );
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("", pBad.AccountEmail ?? "", "Username containing newline must be ignored");

            // Rule 1: inactive default profile must NEVER be overwritten by default system app_storage.json
            cfg.ActiveProfileId = p.Id;
            store.SaveAtomic(cfg);
            string defStorage = Path.Combine(fakeDefaultDir, "app_storage.json");
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"other.account@example.com\"}", Encoding.UTF8);
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("owner@example.com", def.AccountEmail, "Inactive default profile email must not be overwritten");

            // Rule 2: inactive isolated profile with existing email must NOT be overwritten
            cfg.ActiveProfileId = def.Id;
            def.LastUsedAt = DateTime.UtcNow.AddMinutes(5).ToString("o");
            store.SaveAtomic(cfg);
            File.WriteAllText(
                Path.Combine(pDir, "app_storage.json"),
                "{\"agy.onboarding.lastLoginUsername\":\"hijacked@example.com\"}",
                Encoding.UTF8
            );
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("demo.user@example.com", p.AccountEmail, "Inactive isolated profile email must not be overwritten");

            // Rule 4a: stale default app_storage.json older than LastUsedAt must NOT overwrite active default email
            File.SetLastWriteTimeUtc(defStorage, DateTime.UtcNow.AddMinutes(-30));
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("owner@example.com", def.AccountEmail, "Stale default app_storage.json must not overwrite email");

            // Rule 4b: fresh default app_storage.json matching LastQuotaSwapDefaultStorageWriteUtc must NOT overwrite
            DateTime swapWrite = DateTime.UtcNow.AddMinutes(10);
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"swapped@example.com\"}", Encoding.UTF8);
            File.SetLastWriteTimeUtc(defStorage, swapWrite);
            QuotaService.LastQuotaSwapDefaultStorageWriteUtc = File.GetLastWriteTimeUtc(defStorage);
            try
            {
                store.RefreshAccountEmails(cfg, fakeDefaultDir);
                AssertEqual("owner@example.com", def.AccountEmail, "QuotaSwap-touched app_storage.json must not overwrite default email");
            }
            finally
            {
                QuotaService.LastQuotaSwapDefaultStorageWriteUtc = DateTime.MinValue;
            }

            // Fresh legitimate login on active default (newer than LastUsedAt and not from QuotaSwap) SHOULD update
            DateTime legitWrite = DateTime.UtcNow.AddMinutes(12);
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"new.owner@example.com\"}", Encoding.UTF8);
            File.SetLastWriteTimeUtc(defStorage, legitWrite);
            bool updated = store.RefreshAccountEmails(cfg, fakeDefaultDir);
            Assert(updated, "Fresh active default login should update email");
            AssertEqual("new.owner@example.com", def.AccountEmail, "Updated default email mismatch");
        }

        private static void TestTryReloadExisting(string root)
        {
            string dir = NewSubDir(root, "ps-reload");
            var store = new ProfileStore(dir);
            Assert(store.TryReloadExisting() == null, "Missing config should return null");

            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            cfg.Language = "fa";
            store.SaveAtomic(cfg);

            SwitcherConfig reloaded = store.TryReloadExisting();
            Assert(reloaded != null && reloaded.Language == "fa", "TryReloadExisting should return latest saved config");

            File.WriteAllText(store.ConfigPath, "{broken", Encoding.UTF8);
            Assert(store.TryReloadExisting() == null, "Corrupt config should return null without throwing");
            Assert(Directory.GetFiles(dir, "profiles.json.corrupt.*").Length == 0, "TryReloadExisting must not modify disk");
        }

        private static void TestProcessGuard(string root)
        {
            string agyDir = NewSubDir(root, "Antigravity");
            string siblingDir = NewSubDir(root, "Antigravity-Backup");
            Assert(ProcessGuard.IsInsideDirectory(Path.Combine(agyDir, "language_server.exe"), agyDir), "Exact child must match");
            Assert(!ProcessGuard.IsInsideDirectory(Path.Combine(siblingDir, "language_server.exe"), agyDir), "Sibling prefix must NOT match");

            string lockPath = Path.Combine(root, "test.agylock");
            using (FileLockHandle h1 = ProcessGuard.AcquireLock(lockPath, 500))
            {
                Assert(h1 != null, "First lock acquisition must succeed");
                using (FileLockHandle h2 = ProcessGuard.AcquireLock(lockPath, 250))
                {
                    Assert(h2 == null, "Second overlapping lock must time out and return null");
                }
            }
            using (FileLockHandle h3 = ProcessGuard.AcquireLock(lockPath, 500))
            {
                Assert(h3 != null, "Re-acquiring released lock must succeed");
            }
        }

        private static void TestLauncher(string root)
        {
            string fakeExe = Path.Combine(NewSubDir(root, "launcher-bin"), "Antigravity.exe");
            File.WriteAllText(fakeExe, "stub", Encoding.UTF8);
            string found = Launcher.FindAntigravityExe(fakeExe);
            AssertEqual(Path.GetFullPath(fakeExe), found, "FindAntigravityExe should prefer valid configured path");
        }

        private static void TestQuotaSnapshotInactive(string root)
        {
            string dir = NewSubDir(root, "quota-snap");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            ProfileItem inactive = store.AddBlankProfile(cfg);

            string err;
            QuotaSnapshot snap = QuotaService.FetchQuotaForProfile(store, "default", inactive.Id, out err);
            Assert(snap == null, "Unsaved inactive account should return null snapshot");
            Assert(!string.IsNullOrEmpty(err), "Unsaved inactive account should explain missing session");
        }

        private static void TestPrettyPrintJson()
        {
            string compact = "{\"emptyObj\":{},\"emptyArr\":[],\"text\":\"a:b,c{d}\"}";
            string pretty = ProfileStore.PrettyPrintJson(compact);
            Assert(pretty.Contains("\"emptyObj\": {}"), "Empty object should stay compact");
            Assert(pretty.Contains("\"emptyArr\": []"), "Empty array should stay compact");
            Assert(pretty.Contains("\"text\": \"a:b,c{d}\""), "String literal must stay intact");
        }

        private static void TestVaultRoundTrip(string root)
        {
            string dir = NewSubDir(root, "vault-rt");
            byte[] secret1 = Encoding.UTF8.GetBytes("dummy-non-secret-test-bytes-1");
            byte[] secret2 = Encoding.UTF8.GetBytes("dummy-non-secret-test-bytes-2");
            var entries = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "u1", Persist = 2, Blob = secret1 },
                new CredentialEntry { TargetName = "gemini:antigravity-unified", UserName = "u2", Persist = 2, Blob = secret2 }
            };

            CredentialVault.SaveVaultAtomic(dir, entries);
            Assert(CredentialVault.HasSavedVault(dir), "Vault must report saved");
            Assert(File.Exists(CredentialVault.GetVaultFilePath(dir)), "Main DPAPI file must exist");
            Assert(File.Exists(CredentialVault.GetVaultBackupPath(dir)), "Backup DPAPI file must exist");

            // Ensure plaintext does NOT appear on disk
            byte[] onDisk = File.ReadAllBytes(CredentialVault.GetVaultFilePath(dir));
            string rawText = Encoding.UTF8.GetString(onDisk);
            Assert(!rawText.Contains("dummy-non-secret-test-bytes-1"), "Vault file must be encrypted");

            bool recovered;
            List<CredentialEntry> loaded = CredentialVault.LoadVault(dir, out recovered);
            Assert(!recovered, "Main vault load should not recover from backup");
            Assert(loaded.Count == 2, "Should load 2 managed entries");
            AssertEqual("dummy-non-secret-test-bytes-1", Encoding.UTF8.GetString(loaded[0].Blob), "Blob 1 mismatch");
            AssertEqual("dummy-non-secret-test-bytes-2", Encoding.UTF8.GetString(loaded[1].Blob), "Blob 2 mismatch");

            CredentialVault.ClearEntriesInMemory(loaded);
            foreach (byte b in loaded[0].Blob) Assert(b == 0, "ClearEntriesInMemory must zero blob 0");
            foreach (byte b in loaded[1].Blob) Assert(b == 0, "ClearEntriesInMemory must zero blob 1");
        }

        private static void TestVaultBackupRecovery(string root)
        {
            string dir = NewSubDir(root, "vault-bak");
            var entries = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "u", Persist = 2, Blob = new byte[] { 1, 2, 3, 4 } }
            };
            CredentialVault.SaveVaultAtomic(dir, entries);

            File.WriteAllBytes(CredentialVault.GetVaultFilePath(dir), new byte[] { 9, 9, 9, 9, 9 });
            bool recovered;
            List<CredentialEntry> loaded = CredentialVault.LoadVault(dir, out recovered);
            Assert(recovered, "Should recover from backup DPAPI file");
            Assert(loaded.Count == 1 && loaded[0].Blob.Length == 4 && loaded[0].Blob[3] == 4, "Recovered payload mismatch");

            File.WriteAllBytes(CredentialVault.GetVaultBackupPath(dir), new byte[] { 8, 8, 8 });
            bool threw = false;
            try
            {
                bool r2;
                CredentialVault.LoadVault(dir, out r2);
            }
            catch (InvalidDataException)
            {
                threw = true;
            }
            Assert(threw, "Corrupt main and backup vaults must throw InvalidDataException");
        }

        private static void TestVaultAllowlist(string root)
        {
            string dir = NewSubDir(root, "vault-allow");
            byte[] entropy = Encoding.UTF8.GetBytes("AntigravitySwitcher.CredentialVault.v1");
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write(Encoding.ASCII.GetBytes("AGYCV1"));
                bw.Write((int)1);
                bw.Write((int)2);
                bw.Write("gemini:antigravity");
                bw.Write("u");
                bw.Write((uint)2);
                bw.Write((int)3);
                bw.Write(new byte[] { 10, 20, 30 });
                bw.Write("other:unmanaged-target");
                bw.Write("x");
                bw.Write((uint)2);
                bw.Write((int)2);
                bw.Write(new byte[] { 99, 98 });
                bw.Flush();
                payload = ms.ToArray();
            }

            byte[] encrypted = ProtectedData.Protect(payload, entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(CredentialVault.GetVaultFilePath(dir), encrypted);

            bool recovered;
            List<CredentialEntry> loaded = CredentialVault.LoadVault(dir, out recovered);
            Assert(loaded.Count == 1, "Unmanaged target must be dropped by allowlist");
            AssertEqual("gemini:antigravity", loaded[0].TargetName, "Only managed target should remain");
        }

        private static void TestVaultApplyRejectsUnmanaged()
        {
            var badEntries = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "evil:not-allowed", UserName = "u", Persist = 2, Blob = new byte[] { 1, 2 } }
            };
            bool threw = false;
            try
            {
                CredentialVault.ApplyLiveCredentials(badEntries);
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }
            Assert(threw, "ApplyLiveCredentials must reject unmanaged targets");
        }

        private static void TestPerformSwitchMissingTarget(string root)
        {
            string dir = NewSubDir(root, "switch-missing");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);

            string err;
            bool ok = Program.PerformSwitch(store, cfg, "does-not-exist", true, out err);
            Assert(!ok && !string.IsNullOrEmpty(err), "PerformSwitch must fail cleanly on unknown profile");
        }

        private static void TestQuotaModels()
        {
            AssertEqual("Gemini Helium", QuotaService.StripEffortLevel("Gemini Helium (High)"), "Strip (High)");
            AssertEqual("Gemini Helium", QuotaService.StripEffortLevel("Gemini Helium (XHigh)"), "Strip (XHigh)");
            AssertEqual("Gemini Hydrogen", QuotaService.StripEffortLevel("Gemini Hydrogen (Low)"), "Strip (Low)");
            AssertEqual("Claude Sonnet", QuotaService.StripEffortLevel("Claude Sonnet (Thinking)"), "Strip (Thinking)");
            AssertEqual("Gemini Plain", QuotaService.StripEffortLevel("Gemini Plain"), "Leave plain model unchanged");

            var dedup = QuotaService.GetDistinctBaseModels(new[]
            {
                "Gemini Helium (High)",
                "gemini helium (low)",
                "Gemini Hydrogen (Medium)",
                "Gemini Hydrogen (Max)"
            });
            Assert(dedup.Count == 2, "Expected 2 distinct base models, got " + dedup.Count);
            AssertEqual("Gemini Helium", dedup[0], "First base model mismatch");
            AssertEqual("Gemini Hydrogen", dedup[1], "Second base model mismatch");
        }

        private static void TestQuotaFormatting()
        {
            var snap = new QuotaSnapshot
            {
                UpdatedAt = DateTime.UtcNow.ToString("o"),
                Groups = new List<QuotaGroup>
                {
                    new QuotaGroup
                    {
                        Name = "Gemini",
                        Buckets = new List<QuotaBucket>
                        {
                            new QuotaBucket { Window = "5h", Name = "5-hour limit", RemainingFraction = 0.75, ResetTime = DateTime.UtcNow.AddHours(2).ToString("o") },
                            new QuotaBucket { Window = "weekly", Name = "Weekly limit", RemainingFraction = 0.42, ResetTime = DateTime.UtcNow.AddDays(3).ToString("o") },
                            new QuotaBucket { Window = "ignored", Name = "Invalid", RemainingFraction = -1 }
                        }
                    }
                },
                AvailableModels = new List<string> { "Gemini Helium (High)", "Gemini Helium (Low)", "Gemini Hydrogen (Medium)" }
            };

            I18n.SetLanguage("en");
            string en = QuotaService.FormatShortSummary(snap);
            Assert(en.Contains("5h: 75%") && en.Contains("Weekly: 42%"), "English summary mismatch: " + en);

            I18n.SetLanguage("fa");
            string fa = QuotaService.FormatShortSummary(snap);
            Assert(fa.Contains("۵ ساعته: 75%") && fa.Contains("هفتگی: 42%"), "Persian summary mismatch: " + fa);

            I18n.SetLanguage("en");
            var profile = new ProfileItem { Id = "p1", Name = "Demo", AccountEmail = "demo@example.com", Quota = snap };
            string report = QuotaService.FormatDetailedReport(profile);
            Assert(report.Contains("Account: demo@example.com"), "Report missing account header");
            Assert(report.Contains("Available models (2)"), "Report should count distinct base models");
        }

        private static void TestI18n()
        {
            AssertEqual("en", I18n.Normalize(""), "Empty should normalize to en");
            AssertEqual("en", I18n.Normalize("de"), "Unknown should normalize to en");
            AssertEqual("fa", I18n.Normalize(" FA "), "FA should normalize to fa");

            I18n.SetLanguage("en");
            Assert(I18n.IsEnglish && !I18n.IsRtl, "EN flags mismatch");
            AssertEqual("EN", I18n.T("FA", "EN"), "T() en");
            AssertEqual("1 model", I18n.ModelsCount(1), "Singular model");
            AssertEqual("2 models", I18n.ModelsCount(2), "Plural models");
            AssertEqual("English", I18n.LanguageLabel("en"), "Language label EN");

            I18n.SetLanguage("fa");
            Assert(!I18n.IsEnglish && I18n.IsRtl, "FA flags mismatch");
            AssertEqual("FA", I18n.T("FA", "EN"), "T() fa");
            AssertEqual("روشن", I18n.ThemeModeLabel("light"), "Theme light FA");
        }

        private static void TestThemeHelpers()
        {
            AssertEqual("dark", Theme.NormalizeMode("unknown"), "Unknown theme mode defaults to dark");
            Theme.ApplyMode("light");
            Assert(!Theme.IsDark, "Light mode must set IsDark=false");
            Theme.ApplyMode("dark");
            Assert(Theme.IsDark, "Dark mode must set IsDark=true");

            AssertEqual("ab••••@gmail.com", Theme.MaskEmail("abcdef@gmail.com"), "Mask normal email");
            AssertEqual("a••••@gmail.com", Theme.MaskEmail("ab@gmail.com"), "Mask short email");
            AssertEqual("De••••", Theme.MaskEmail("DemoName"), "Mask non-email");

            I18n.SetLanguage("en");
            AssertEqual("Resetting soon", Theme.FormatCountdown(DateTime.UtcNow.AddMinutes(-5).ToString("o")), "Past countdown");
            Assert(Theme.FormatCountdown(DateTime.UtcNow.AddDays(2).AddHours(3).ToString("o")).StartsWith("Resets in 2d"), "Days countdown");
            AssertEqual("Never", Theme.FormatRelativePast(""), "Empty relative past");
            AssertEqual("Just now", Theme.FormatRelativePast(DateTime.UtcNow.AddSeconds(-10).ToString("o")), "Just now");

            Assert(Theme.PaletteHexes.Length >= 5, "PaletteHexes should have colors");
            foreach (string hex in Theme.PaletteHexes)
            {
                Assert(hex.StartsWith("#", StringComparison.Ordinal) && hex.Length == 7, "Invalid palette hex: " + hex);
            }
        }

        private static void TestPluginInstallerPathAndLifecycle(string root)
        {
            string dir = PluginInstaller.GetPluginDir();
            string expectedSuffix = Path.Combine(".gemini", "config", "plugins", "account-switcher");
            Assert(dir.EndsWith(expectedSuffix, StringComparison.OrdinalIgnoreCase), "Unexpected plugin dir: " + dir);

            string fakeHome = NewSubDir(root, "fake-home");
            string pluginsRoot = Path.Combine(fakeHome, ".gemini", "config", "plugins");
            string targetDir = PluginInstaller.GetPluginDirForHome(fakeHome);
            string fakeExeDir = NewSubDir(root, "app with spaces");
            string fakeExe = Path.Combine(fakeExeDir, "Antigravity Switcher.exe");
            File.WriteAllText(fakeExe, "stub", Encoding.UTF8);

            PluginInstaller.InstallTo(fakeExe, targetDir);
            Assert(File.Exists(Path.Combine(targetDir, "plugin.json")), "plugin.json must be installed");
            Assert(File.Exists(Path.Combine(targetDir, "mcp_server.js")), "mcp_server.js must be installed");
            Assert(File.Exists(Path.Combine(targetDir, "mcp_config.json")), "mcp_config.json must be generated");
            Assert(File.Exists(Path.Combine(targetDir, "launcher-config.json")), "launcher-config.json must be generated");

            // Refuse deleting a path outside expected plugins root
            string decoyDir = NewSubDir(root, "decoy-keep");
            bool threwWrong = false;
            try { PluginInstaller.UninstallFrom(decoyDir, pluginsRoot); }
            catch (InvalidOperationException) { threwWrong = true; }
            Assert(threwWrong && Directory.Exists(decoyDir), "UninstallFrom must refuse unexpected directory");

            // Allow deleting exact expected account-switcher dir
            PluginInstaller.UninstallFrom(targetDir, pluginsRoot);
            Assert(!Directory.Exists(targetDir), "UninstallFrom must remove exact plugin directory");
        }
    }
}
