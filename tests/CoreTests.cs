using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AntigravitySwitcher;

namespace AntigravitySwitcherTests
{
    internal static class CoreTests
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--standalone")
            {
                return RunStubLanguageServer(args);
            }

            string tempRoot = Path.Combine(Path.GetTempPath(), "AgySwitcherTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            Program.LogDirectoryOverride = tempRoot;

            try
            {
                Run("ProfileStore.DefaultAndAtomicSave", delegate { TestProfileStoreDefaultAndAtomic(tempRoot); });
                Run("ProfileStore.MissingMainRecoversFromBackup", delegate { TestProfileStoreMissingMainRecovery(tempRoot); });
                Run("ProfileStore.CorruptMainRecoversFromBackup", delegate { TestProfileStoreCorruptMainRecovery(tempRoot); });
                Run("ProfileStore.CorruptNoBackupCreatesFresh", delegate { TestProfileStoreCorruptNoBackup(tempRoot); });
                Run("ProfileStore.AddAndRemoveConstraints", delegate { TestProfileStoreAddAndRemove(tempRoot); });
                Run("ProfileStore.SanitizeAndGenerateId", TestProfileIdHelpers);
                Run("ProfileStore.RefreshAccountEmails", delegate { TestRefreshAccountEmails(tempRoot); });
                Run("ProfileStore.NormalizeNullDupAndActive", delegate { TestNormalizeNullDupAndActive(tempRoot); });
                Run("ProfileStore.CrossProcessQuotaSwapMarker", delegate { TestCrossProcessQuotaSwapMarker(tempRoot); });
                Run("ProfileStore.TryReloadExisting", delegate { TestTryReloadExisting(tempRoot); });
                Run("ProfileStore.PrettyPrintJson", TestPrettyPrintJson);

                Run("ProcessGuard.DirectoryBoundaryAndLock", delegate { TestProcessGuard(tempRoot); });
                Run("Launcher.FindPreferredExe", delegate { TestLauncher(tempRoot); });

                Run("CredentialVault.DpapiRoundTripAndZeroing", delegate { TestVaultRoundTrip(tempRoot); });
                Run("CredentialVault.EmptySnapshotRoundTrip", delegate { TestEmptySnapshotRoundTrip(tempRoot); });
                Run("CredentialVault.BackupRecoveryAndCorruption", delegate { TestVaultBackupRecovery(tempRoot); });
                Run("CredentialVault.AllowlistDropsUnmanagedTargets", delegate { TestVaultAllowlist(tempRoot); });
                Run("CredentialVault.ApplyRejectsUnmanagedTarget", TestVaultApplyRejectsUnmanaged);

                Run("Program.PerformSwitchMissingTarget", delegate { TestPerformSwitchMissingTarget(tempRoot); });
                Run("Program.MergeQuotaSnapshotPreservesConcurrentChanges", delegate { TestMergeQuotaSnapshot(tempRoot); });
                Run("Program.UpdateLanguageAtomic", delegate { TestUpdateLanguageAtomic(tempRoot); });
                Run("Program.PerformSwitchAlwaysConfirmWhenClosed", delegate { TestPerformSwitchAlwaysConfirm(tempRoot); });

                Run("QuotaService.StripEffortAndDeduplicate", TestQuotaModels);
                Run("QuotaService.FormatShortAndDetailed", TestQuotaFormatting);
                Run("QuotaService.FormatDetailedHandlesNullGroups", TestQuotaFormatNullGroups);
                Run("QuotaService.SnapshotInactiveWithoutVault", delegate { TestQuotaSnapshotInactive(tempRoot); });
                Run("QuotaService.SwapPartialFailureRollsBack", delegate { TestQuotaSwapPartialFailureRollback(tempRoot); });
                Run("QuotaService.SwapRestoreFailureKeepsJournal", delegate { TestQuotaSwapRestoreFailureKeepsJournal(tempRoot); });
                Run("QuotaService.RecoveryPersistsDefaultMarker", delegate { TestRecoveryPersistsMarker(tempRoot); });
                Run("LanguageServerQuota.ParseQuotaJson", TestLanguageServerQuotaJsonParse);
                Run("LanguageServerQuota.ExeDiscovery", delegate { TestLanguageServerExeDiscovery(tempRoot); });
                Run("LanguageServerQuota.MainInstanceAndProfileMatch", delegate { TestLanguageServerProfileMatch(tempRoot); });
                Run("LanguageServerQuota.TempPidRegistryAndCleanup", delegate { TestLanguageServerTempPidRegistry(tempRoot); });
                Run("LanguageServerQuota.SameAccountProfileMismatch", delegate { TestLanguageServerSameAccountMatch(tempRoot); });
                Run("LanguageServerQuota.CappedReadAndConcurrentPidRegistry", delegate { TestLanguageServerCappedReadAndConcurrentPidRegistry(tempRoot); });
                Run("LanguageServerQuota.RunTempLanguageServerQuota", delegate { TestRunTempLanguageServerQuota(tempRoot); });
                Run("NativeProcess.CleanEnvBlockDedup", TestNativeProcessEnvBlock);
                Run("QuotaService.NonFiniteAndNullSafety", TestQuotaNonFiniteAndNullSafety);
                Run("ProfileStore.ReservedIdsAndReadOnly", delegate { TestProfileStoreHardening(tempRoot); });
                Run("QuotaService.PreserveAvailableModels", delegate { TestPreserveAvailableModels(tempRoot); });
                Run("ProfileStore.MutateConfigLockedAndEmailSync", delegate { TestMutateConfigLocked(tempRoot); });
                Run("Program.MergeQuotaMissingProfile", delegate { TestMergeQuotaMissingProfile(tempRoot); });
                Run("UpdateChecker.CompareParseAndTrust", TestUpdateChecker);
                Run("UpdateChecker.Sha256HostAndScript", delegate { TestUpdateInstallerHelpers(tempRoot); });
                Run("UpdateChecker.ReleaseSignatureVerification", TestReleaseSignatureVerification);
                Run("SwitcherConfig.AutoCheckUpdatesBackCompat", delegate { TestAutoCheckUpdatesBackCompat(tempRoot); });

                Run("I18n.NormalizeAndLabels", TestI18n);
                Run("Theme.ModesMaskAndDates", TestThemeHelpers);
                Run("PluginInstaller.PathShapeAndTempLifecycle", delegate { TestPluginInstallerPathAndLifecycle(tempRoot); });
                Run("Cycle2.HardeningRegressions", delegate { TestCycle2Regressions(tempRoot); });
            }
            finally
            {
                Program.LogDirectoryOverride = null;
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
            AssertEqual("demo.user@example.com", p.Name, "Should also store Gmail as profile Name after login");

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
            AssertEqual("new.owner@example.com", def.Name, "Updated default profile Name should match Gmail");
        }

        private static void TestNormalizeNullDupAndActive(string root)
        {
            string dir = NewSubDir(root, "ps-normalize");
            var store = new ProfileStore(dir);
            File.WriteAllText(
                store.ConfigPath,
                "{\"SchemaVersion\":1,\"ActiveProfileId\":\"nonexistent\",\"Profiles\":[null,{\"Id\":\"dup\",\"Name\":\"First\"},{\"Id\":\"DUP\",\"Name\":\"Second\"}]}",
                Encoding.UTF8
            );

            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            Assert(cfg.Profiles.Count == 3, "Expected default + 2 deduplicated profiles, got " + cfg.Profiles.Count);
            foreach (ProfileItem item in cfg.Profiles)
            {
                Assert(item != null, "Normalize must remove null entries");
            }
            Assert(store.FindById(cfg, "dup") != null, "First duplicate ID must remain");
            Assert(store.FindById(cfg, "DUP-2") != null, "Second duplicate ID must be renamed uniquely");
            AssertEqual("default", cfg.ActiveProfileId, "Invalid ActiveProfileId must reset to default");
            Assert(store.FindById(cfg, "missing") == null, "FindById must handle list safely");
        }

        private static void TestCrossProcessQuotaSwapMarker(string root)
        {
            string dir = NewSubDir(root, "ps-xp-marker");
            string fakeDefaultDir = NewSubDir(root, "ps-xp-default-sys");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            ProfileItem def = cfg.Profiles[0];
            def.AccountEmail = "owner@example.com";
            def.LastUsedAt = DateTime.UtcNow.AddMinutes(-5).ToString("o");
            store.SaveAtomic(cfg);

            string defStorage = Path.Combine(fakeDefaultDir, "app_storage.json");
            DateTime swapWrite = DateTime.UtcNow.AddMinutes(10);
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"other@example.com\"}", Encoding.UTF8);
            File.SetLastWriteTimeUtc(defStorage, swapWrite);

            // Simulate another process having written quotaswap.marker, with in-memory static cleared
            QuotaService.PersistQuotaSwapMarker(store, File.GetLastWriteTimeUtc(defStorage));
            QuotaService.LastQuotaSwapDefaultStorageWriteUtc = DateTime.MinValue;
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("owner@example.com", def.AccountEmail, "Disk quotaswap.marker must protect default email cross-process");

            // Simulate an active pending journal from another process
            DateTime anotherWrite = DateTime.UtcNow.AddMinutes(12);
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"pending@example.com\"}", Encoding.UTF8);
            File.SetLastWriteTimeUtc(defStorage, anotherWrite);
            string journalPath = QuotaService.GetPendingJournalPath(store);
            CredentialVault.SaveSnapshotFileAtomic(journalPath, new List<CredentialEntry>());
            try
            {
                store.RefreshAccountEmails(cfg, fakeDefaultDir);
                AssertEqual("owner@example.com", def.AccountEmail, "Pending journal must block reading default app_storage.json");
            }
            finally
            {
                if (File.Exists(journalPath)) File.Delete(journalPath);
            }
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

        private static void TestEmptySnapshotRoundTrip(string root)
        {
            string snapPath = Path.Combine(NewSubDir(root, "vault-empty-snap"), "quotaswap.pending.dpapi");
            CredentialVault.SaveSnapshotFileAtomic(snapPath, new List<CredentialEntry>());
            Assert(File.Exists(snapPath), "Empty snapshot file must be created");
            List<CredentialEntry> loaded = CredentialVault.LoadSnapshotFile(snapPath);
            Assert(loaded != null && loaded.Count == 0, "Empty snapshot must decrypt to 0 entries");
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

            string logPath = Path.Combine(root, "switch.log");
            Assert(File.Exists(logPath), "Test switch.log should be redirected into temp root");
            string logText = File.ReadAllText(logPath, Encoding.UTF8);
            Assert(logText.Contains("target=does-not-exist"), "Redirected log should contain test entry");
            Assert(System.Text.RegularExpressions.Regex.IsMatch(logText, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z"), "Log timestamp must be UTC ISO-8601");
            Assert(!File.Exists(Path.Combine(root, "switch.log.lock")), "switch.log.lock must be cleaned up");
        }

        private static void TestMergeQuotaSnapshot(string root)
        {
            string dir = NewSubDir(root, "merge-quota");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            ProfileItem p2 = store.AddProfile(cfg, "Second", "", "#10B981");

            // Simulate concurrent change in GUI while CLI sync was running
            cfg.ActiveProfileId = p2.Id;
            cfg.Language = "fa";
            cfg.ThemeMode = "light";
            store.SaveAtomic(cfg);

            var snap = new QuotaSnapshot { UpdatedAt = "2026-12-21T00:00:00Z" };
            string err;
            bool ok = Program.MergeQuotaSnapshot(store, "default", snap, out err);
            Assert(ok, "MergeQuotaSnapshot must succeed: " + err);

            SwitcherConfig reloaded = store.TryReloadExisting();
            AssertEqual(p2.Id, reloaded.ActiveProfileId, "MergeQuotaSnapshot must preserve concurrent ActiveProfileId");
            AssertEqual("fa", reloaded.Language, "MergeQuotaSnapshot must preserve concurrent Language");
            AssertEqual("light", reloaded.ThemeMode, "MergeQuotaSnapshot must preserve concurrent ThemeMode");
            ProfileItem def = store.FindById(reloaded, "default");
            Assert(def != null && def.Quota != null && def.Quota.UpdatedAt == "2026-12-21T00:00:00Z", "Quota must be merged onto target profile");
        }

        private static void TestUpdateLanguageAtomic(string root)
        {
            string dir = NewSubDir(root, "set-lang");
            var store = new ProfileStore(dir);
            string warn;
            store.Load(out warn);

            string err;
            Assert(Program.UpdateLanguageAtomic(store, "fa", out err), "UpdateLanguageAtomic(fa) failed: " + err);
            AssertEqual("fa", store.TryReloadExisting().Language, "Language should be updated to fa");
            Assert(File.Exists(store.BackupPath), "profiles.json.bak should be updated");
        }

        private static void TestPerformSwitchAlwaysConfirm(string root)
        {
            string dir = NewSubDir(root, "switch-confirm");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            string fakeExe = Path.Combine(NewSubDir(root, "switch-confirm-bin"), "Antigravity.exe");
            File.WriteAllText(fakeExe, "stub", Encoding.UTF8);
            cfg.AntigravityExePath = fakeExe;
            store.SaveAtomic(cfg);

            bool prompted = false;
            string err;
            bool ok = Program.PerformSwitch(
                store,
                cfg,
                "default",
                false,
                out err,
                null,
                delegate(string title, string message, ModernDialogKind kind, string okText, string cancelText, bool danger)
                {
                    prompted = true;
                    return false;
                },
                true
            );
            Assert(prompted, "alwaysConfirm must prompt even when Antigravity is not running");
            Assert(!ok && string.IsNullOrEmpty(err), "Declining confirmation must cancel cleanly without error");
        }

        private static void TestQuotaFormatNullGroups()
        {
            var profile = new ProfileItem
            {
                Id = "p1",
                Name = "Demo",
                Quota = new QuotaSnapshot { UpdatedAt = DateTime.UtcNow.ToString("o"), Groups = null, AvailableModels = null }
            };
            string report = QuotaService.FormatDetailedReport(profile);
            Assert(report.Contains("Account: Demo"), "FormatDetailedReport must handle null Groups safely");
        }

        private static void TestQuotaSwapPartialFailureRollback(string root)
        {
            string dir = NewSubDir(root, "swap-partial-fail");
            var store = new ProfileStore(dir);
            string warn;
            store.Load(out warn);

            var live = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "live", Persist = 2, Blob = new byte[] { 1, 2 } }
            };
            var target = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "target", Persist = 2, Blob = new byte[] { 3, 4 } }
            };

            bool targetAttempted = false;
            bool rolledBack = false;
            string err;
            QuotaSnapshot snap = QuotaService.ExecuteQuotaSwap(
                store,
                "p2",
                delegate { return live; },
                delegate { return target; },
                delegate(List<CredentialEntry> entries)
                {
                    if (!targetAttempted)
                    {
                        targetAttempted = true;
                        throw new InvalidOperationException("Simulated partial write failure");
                    }
                    rolledBack = (entries != null && entries.Count == 1 && entries[0].UserName == "live");
                },
                delegate(out string fetchErr) { fetchErr = null; return new QuotaSnapshot(); },
                out err
            );
            Assert(snap == null, "Partial swap failure must return null");
            Assert(rolledBack, "Partial swap failure must roll back live snapshot");
            Assert(!QuotaService.HasPendingJournal(store), "Pending journal must be removed after successful rollback");
        }

        private static void TestQuotaSwapRestoreFailureKeepsJournal(string root)
        {
            string dir = NewSubDir(root, "swap-restore-fail");
            var store = new ProfileStore(dir);
            string warn;
            store.Load(out warn);

            var live = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "live", Persist = 2, Blob = new byte[] { 1, 2 } }
            };
            var target = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "target", Persist = 2, Blob = new byte[] { 3, 4 } }
            };

            int callCount = 0;
            string err;
            QuotaSnapshot snap = QuotaService.ExecuteQuotaSwap(
                store,
                "p2",
                delegate { return live; },
                delegate { return target; },
                delegate(List<CredentialEntry> entries)
                {
                    callCount++;
                    if (callCount >= 2)
                    {
                        throw new InvalidOperationException("Simulated restore failure");
                    }
                },
                delegate(out string fetchErr) { fetchErr = null; return new QuotaSnapshot { UpdatedAt = "2026-12-21T00:00:00Z" }; },
                out err
            );
            Assert(snap == null, "Restore failure must return null so caller does not report false success");
            Assert(!string.IsNullOrEmpty(err) && err.Contains("recovery journal"), "Restore failure must report honest recovery message: " + err);
            Assert(QuotaService.HasPendingJournal(store), "Pending journal must remain on disk when restore fails");
            List<CredentialEntry> recoveredEntries = CredentialVault.LoadSnapshotFile(QuotaService.GetPendingJournalPath(store));
            Assert(recoveredEntries.Count == 1 && recoveredEntries[0].UserName == "live", "Pending journal must contain original live snapshot");
        }

        private static void TestRecoveryPersistsMarker(string root)
        {
            string dir = NewSubDir(root, "recover-marker");
            string fakeDefaultDir = NewSubDir(root, "recover-marker-default");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            ProfileItem def = cfg.Profiles[0];
            def.AccountEmail = "owner@example.com";
            def.LastUsedAt = DateTime.UtcNow.AddMinutes(-10).ToString("o");
            store.SaveAtomic(cfg);

            string defStorage = Path.Combine(fakeDefaultDir, "app_storage.json");
            DateTime crashWrite = DateTime.UtcNow.AddMinutes(5);
            File.WriteAllText(defStorage, "{\"agy.onboarding.lastLoginUsername\":\"other@example.com\"}", Encoding.UTF8);
            File.SetLastWriteTimeUtc(defStorage, crashWrite);

            var live = new List<CredentialEntry>
            {
                new CredentialEntry { TargetName = "gemini:antigravity", UserName = "live", Persist = 2, Blob = new byte[] { 7, 8 } }
            };
            CredentialVault.SaveSnapshotFileAtomic(QuotaService.GetPendingJournalPath(store), live);

            bool restored = false;
            bool ok = QuotaService.RecoverPendingQuotaSwapUnderLock(
                store,
                delegate(List<CredentialEntry> entries) { restored = (entries != null && entries.Count == 1); },
                fakeDefaultDir
            );
            Assert(ok && restored, "Recovery must restore saved snapshot");
            Assert(!QuotaService.HasPendingJournal(store), "Pending journal must be removed after recovery");

            // Clear in-memory static to prove marker persisted on disk protects default email
            QuotaService.LastQuotaSwapDefaultStorageWriteUtc = DateTime.MinValue;
            store.RefreshAccountEmails(cfg, fakeDefaultDir);
            AssertEqual("owner@example.com", def.AccountEmail, "Recovery marker must stop default email overwrite");
        }

        private static void TestMutateConfigLocked(string root)
        {
            string dir = NewSubDir(root, "mutate-locked");
            var store = new ProfileStore(dir);
            string warn;
            store.Load(out warn);

            SwitcherConfig updated;
            string err;
            using (FileLockHandle held = ProcessGuard.AcquireLock(store.LockPath, 500))
            {
                Assert(held != null, "Expected to acquire test lock");
                bool okBusy = store.MutateConfigLocked(delegate(SwitcherConfig c) { c.Language = "fa"; }, 150, out updated, out err);
                Assert(!okBusy && !string.IsNullOrEmpty(err), "MutateConfigLocked must refuse to write when lock is held");
            }

            bool okFree = store.MutateConfigLocked(delegate(SwitcherConfig c) { c.Language = "fa"; }, 500, out updated, out err);
            Assert(okFree && updated != null && updated.Language == "fa", "MutateConfigLocked must succeed when lock is free");
            AssertEqual("fa", store.TryReloadExisting().Language, "Mutated language must persist on disk");
        }

        private static void TestMergeQuotaMissingProfile(string root)
        {
            string dir = NewSubDir(root, "merge-missing");
            var store = new ProfileStore(dir);
            string warn;
            store.Load(out warn);
            string err;
            bool ok = Program.MergeQuotaSnapshot(store, "missing", new QuotaSnapshot(), out err);
            Assert(!ok && !string.IsNullOrEmpty(err), "MergeQuotaSnapshot must fail cleanly for missing profile");
        }

        private static void TestUpdateChecker()
        {
            Assert(UpdateChecker.CompareVersions("1.17.0", "1.18.0") > 0, "1.18.0 > 1.17.0");
            Assert(UpdateChecker.CompareVersions("1.17.0", "v1.17.0") == 0, "v1.17.0 == 1.17.0");
            Assert(UpdateChecker.CompareVersions("2.0.0", "1.99.99") < 0, "1.99.99 < 2.0.0");
            Assert(UpdateChecker.CompareVersions("1.17.0", "1.17.1-beta") > 0, "1.17.1 > 1.17.0");

            Assert(UpdateChecker.IsTrustedReleaseUrl("https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/tag/v1.18.0"), "Trusted release URL");
            Assert(!UpdateChecker.IsTrustedReleaseUrl("http://github.com/RahmanTabeshan/Antigravity-Switcher/releases"), "HTTP must be rejected");
            Assert(!UpdateChecker.IsTrustedReleaseUrl("https://github.com.evil.com/RahmanTabeshan/Antigravity-Switcher/releases"), "Spoofed host must be rejected");
            Assert(!UpdateChecker.IsTrustedReleaseUrl("https://github.com/Other/Repo/releases/download/v1.0.0/app.exe"), "Wrong repo must be rejected");

            string sampleJson = "{" +
                "\"tag_name\":\"v1.19.0\"," +
                "\"name\":\"Release v1.19.0\"," +
                "\"html_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/tag/v1.19.0\"," +
                "\"body\":\"Line 1\\nLine 2\"," +
                "\"assets\":[" +
                    "{\"name\":\"Antigravity-Switcher-Setup-1.19.0.exe\",\"size\":2400000,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v1.19.0/Antigravity-Switcher-Setup-1.19.0.exe\"}," +
                    "{\"name\":\"Antigravity-Switcher-Portable-1.19.0.exe\",\"size\":780000,\"browser_download_url\":\"https://evil.example/payload.exe\"}" +
                "]" +
            "}";
            string err;
            UpdateInfo info = UpdateChecker.ParseReleaseJson(sampleJson, "1.18.0", out err);
            Assert(info != null && string.IsNullOrEmpty(err), "ParseReleaseJson failed: " + err);
            Assert(info.IsUpdateAvailable, "Expected update available");
            AssertEqual("1.19.0", info.LatestVersion, "LatestVersion mismatch");
            Assert(!string.IsNullOrEmpty(info.SetupDownloadUrl), "Trusted setup asset URL must be kept");
            AssertEqual("", info.PortableDownloadUrl, "Untrusted portable asset URL must be dropped");
            AssertEqual("2.3 MB", UpdateChecker.FormatFileSize(2400000), "FormatFileSize MB mismatch");
            AssertEqual("761 KB", UpdateChecker.FormatFileSize(780000), "FormatFileSize KB mismatch");
        }

        private static void TestUpdateInstallerHelpers(string root)
        {
            Assert(UpdateChecker.IsTrustedDownloadHost(new Uri("https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v1.0.0/file.exe")), "Own repo github.com HTTPS allowed");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("https://github.com/other/repo/file.exe")), "Other repo on github.com must be rejected");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("https://github.com/RahmanTabeshan/Antigravity-Switcher/%2e%2e/other/repo")), "Encoded traversal must be rejected");
            Assert(UpdateChecker.IsTrustedDownloadHost(new Uri("https://objects.githubusercontent.com/x")), "objects.githubusercontent.com allowed");
            Assert(UpdateChecker.IsTrustedDownloadHost(new Uri("https://release-assets.githubusercontent.com/x")), "release-assets.githubusercontent.com allowed");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("https://raw.githubusercontent.com/x")), "raw.githubusercontent.com must be rejected");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("http://github.com/RahmanTabeshan/Antigravity-Switcher/x")), "HTTP must be rejected");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("https://evilgithubusercontent.com/x")), "Suffix spoof must be rejected");
            Assert(!UpdateChecker.IsTrustedDownloadHost(new Uri("https://github.com.evil.com/x")), "Host spoof must be rejected");

            string dir = NewSubDir(root, "sha-verify");
            string file = Path.Combine(dir, "sample.bin");
            File.WriteAllBytes(file, new byte[] { 0x61, 0x62, 0x63 });
            string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            AssertEqual(expected, UpdateChecker.ComputeFileSha256Hex(file), "SHA-256 of 'abc' mismatch");
            Assert(UpdateChecker.VerifyFileSha256(file, expected), "Valid SHA-256 must pass");
            Assert(!UpdateChecker.VerifyFileSha256(file, "0000000000000000000000000000000000000000000000000000000000000000"), "Wrong SHA-256 must fail");

            var sums = UpdateChecker.ParseSha256Sums(expected + "  Antigravity-Switcher-Setup-1.19.0.exe\ninvalid line\n" + expected.ToUpperInvariant() + " *Portable.exe");
            Assert(sums.Count == 2, "Expected 2 valid checksum entries, got " + sums.Count);
            AssertEqual(expected, sums["Antigravity-Switcher-Setup-1.19.0.exe"], "Parsed Setup hash mismatch");
            AssertEqual(expected, sums["Portable.exe"], "Parsed Portable hash with * mismatch");
            var conflictSums = UpdateChecker.ParseSha256Sums(expected + "  Setup.exe\n" + "0000000000000000000000000000000000000000000000000000000000000000  Setup.exe");
            Assert(conflictSums.Count == 0, "Conflicting duplicate SHA256SUMS entries must be rejected");

            string draftErr;
            Assert(UpdateChecker.ParseReleaseJson("{\"tag_name\":\"v9.9.9\",\"draft\":true}", "1.0.0", out draftErr) == null, "Draft release must be rejected");
            Assert(UpdateChecker.ParseReleaseJson("{\"tag_name\":\"v9.9.9\",\"prerelease\":true}", "1.0.0", out draftErr) == null, "Prerelease must be rejected");

            string curlyEscaped = UpdateChecker.EscapePowerShellSingleQuoted("O\u2019Brien's\u2018App");
            Assert(curlyEscaped.Contains("''") && curlyEscaped.Contains("\u2019\u2019") && curlyEscaped.Contains("\u2018\u2018"),
                "Unicode curly quotes must be doubled for PowerShell 5.1");

            string jsonWithSums = "{" +
                "\"tag_name\":\"v1.19.0\"," +
                "\"html_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/tag/v1.19.0\"," +
                "\"assets\":[" +
                    "{\"name\":\"SHA256SUMS.txt\",\"size\":213,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v1.19.0/SHA256SUMS.txt\"}," +
                    "{\"name\":\"Antigravity-Switcher-Setup-1.19.0.exe\",\"size\":2400000,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v1.19.0/Antigravity-Switcher-Setup-1.19.0.exe\"}" +
                "]" +
            "}";
            string err;
            UpdateInfo info = UpdateChecker.ParseReleaseJson(jsonWithSums, "1.18.1", out err);
            Assert(!string.IsNullOrEmpty(info.ChecksumsDownloadUrl), "ChecksumsDownloadUrl must be populated");
            AssertEqual("Antigravity-Switcher-Setup-1.19.0.exe", info.SetupAssetName, "SetupAssetName mismatch");

            string script = UpdateChecker.BuildPortableReplaceScript(1234, @"C:\Temp\O'Brien\new.exe", @"C:\Apps\O'Brien\Antigravity Switcher.exe", @"C:\Temp\O'Brien");
            Assert(script.Contains("O''Brien"), "Single quotes must be escaped in PowerShell script");
            Assert(script.Contains("$ErrorActionPreference = 'Stop'"), "Self-replace script must fail fast with Stop");
            Assert(script.Contains(".old"), "Script must keep .old backup for rollback");
            string envScript = UpdateChecker.BuildPortableReplaceScriptFromEnv();
            Assert(envScript.Contains("$env:AGY_UPD_SHA256") && envScript.Contains("$hashOk = $false"), "Production env self-replace script must fail closed on missing hash");
            Assert(envScript.Contains("Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $bak"), "Backup must only be removed when target exists");
            string preErr;
            Assert(UpdateChecker.ParseReleaseJson("{\"tag_name\":\"v9.9.9-rc.1\",\"prerelease\":false}", "1.0.0", out preErr) == null, "Prerelease suffix tag must be rejected even if prerelease=false");
            Assert(UpdateChecker.CanWriteToDirectory(dir), "Temp directory should be writable");

            AssertEqual("", UpdateChecker.SanitizeAssetFileName(@"..\..\Setup.exe"), "Asset filename with traversal must be rejected");
            AssertEqual("", UpdateChecker.SanitizeAssetFileName(".."), "Dot-dot asset name must be rejected");
            AssertEqual("Setup.exe", UpdateChecker.SanitizeAssetFileName("Setup.exe"), "Clean leaf asset name must be accepted");
            string capText;
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes("hello world")))
            {
                Assert(UpdateChecker.TryReadCappedUtf8(ms, 32, out capText) && capText == "hello world", "Capped read within limit");
            }
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes("0123456789")))
            {
                Assert(!UpdateChecker.TryReadCappedUtf8(ms, 5, out capText), "Capped read must reject oversized stream");
            }
            Assert(UpdateChecker.IsTrustedApiResponseUri(new Uri("https://api.github.com/repos/a/b")), "api.github.com HTTPS allowed");
            Assert(!UpdateChecker.IsTrustedApiResponseUri(new Uri("https://evil.example/repos/a/b")), "Non-api.github.com host rejected");
        }

        private static void TestReleaseSignatureVerification()
        {
            string pinned = UpdateChecker.PinnedReleasePublicKeyXml;
            Assert(!string.IsNullOrWhiteSpace(pinned), "Pinned public key must not be empty");
            Assert(!pinned.Contains("<D>") && !pinned.Contains("<P>") && !pinned.Contains("<Q>"),
                "Pinned key must NEVER contain private key parameters");
            using (var checkPinned = new RSACryptoServiceProvider(new CspParameters(24)))
            {
                checkPinned.PersistKeyInCsp = false;
                checkPinned.FromXmlString(pinned);
                Assert(checkPinned.PublicOnly && checkPinned.KeySize == 3072, "Pinned key must be a 3072-bit public-only RSA key");
            }

            byte[] sample = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  Antigravity-Switcher-Setup-2.0.0.exe\n");
            string sha256Oid = CryptoConfig.MapNameToOID("SHA256");
            string pubXml;
            string privXml;
            byte[] sigBytes;
            using (var rsa = new RSACryptoServiceProvider(3072, new CspParameters(24)))
            {
                rsa.PersistKeyInCsp = false;
                pubXml = rsa.ToXmlString(false);
                privXml = rsa.ToXmlString(true);
                sigBytes = rsa.SignData(sample, sha256Oid);
            }
            string sigB64 = Convert.ToBase64String(sigBytes);
            Assert(UpdateChecker.VerifyDetachedRsaSignature(sample, sigB64 + "\r\n", pubXml), "Valid RSA-3072 SHA-256 signature must verify");

            byte[] tamperedData = (byte[])sample.Clone();
            tamperedData[0] ^= 0x01;
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(tamperedData, sigB64, pubXml), "Tampered checksum bytes must be rejected");

            byte[] tamperedSig = (byte[])sigBytes.Clone();
            tamperedSig[0] ^= 0x01;
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, Convert.ToBase64String(tamperedSig), pubXml), "Tampered signature must be rejected");

            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, sigB64, pinned), "Signature from wrong key must be rejected");
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, sigB64, privXml), "Private key XML must be rejected by verifier");
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, "not-base64!!!", pubXml), "Invalid base64 must be rejected");
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, "", pubXml), "Empty signature must be rejected");
            string spacedSig = sigB64.Substring(0, 10) + " " + sigB64.Substring(10);
            Assert(!UpdateChecker.VerifyDetachedRsaSignature(sample, spacedSig, pubXml), "Embedded whitespace in base64 signature must be rejected");

            string jsonWithSig = "{" +
                "\"tag_name\":\"v2.0.0\"," +
                "\"html_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/tag/v2.0.0\"," +
                "\"assets\":[" +
                    "{\"name\":\"SHA256SUMS.txt\",\"size\":213,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v2.0.0/SHA256SUMS.txt\"}," +
                    "{\"name\":\"SHA256SUMS.txt.sig\",\"size\":513,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v2.0.0/SHA256SUMS.txt.sig\"}," +
                    "{\"name\":\"Antigravity-Switcher-Setup-2.0.0.exe\",\"size\":2400000,\"browser_download_url\":\"https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v2.0.0/Antigravity-Switcher-Setup-2.0.0.exe\"}" +
                "]" +
            "}";
            string err;
            UpdateInfo info = UpdateChecker.ParseReleaseJson(jsonWithSig, "1.21.1", out err);
            Assert(info != null && !string.IsNullOrEmpty(info.ChecksumsSigDownloadUrl), "ChecksumsSigDownloadUrl must be populated");
            Assert(info.ChecksumsSigSizeBytes == 513, "ChecksumsSigSizeBytes mismatch");

            string jsonBadSigHost = jsonWithSig.Replace("https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/download/v2.0.0/SHA256SUMS.txt.sig", "https://evil.example/SHA256SUMS.txt.sig");
            UpdateInfo badInfo = UpdateChecker.ParseReleaseJson(jsonBadSigHost, "1.21.1", out err);
            Assert(badInfo != null && string.IsNullOrEmpty(badInfo.ChecksumsSigDownloadUrl), "Untrusted signature URL must be rejected");
        }

        private static void TestAutoCheckUpdatesBackCompat(string root)
        {
            string dir = NewSubDir(root, "cfg-autoupdate");
            var store = new ProfileStore(dir);
            File.WriteAllText(store.ConfigPath, "{\"SchemaVersion\":1,\"ActiveProfileId\":\"default\",\"Profiles\":[{\"Id\":\"default\",\"Name\":\"Default\",\"IsDefaultSystemProfile\":true}]}", Encoding.UTF8);
            string warn;
            SwitcherConfig legacy = store.Load(out warn);
            Assert(legacy.AutoCheckUpdates, "Older profiles.json omitting AutoCheckUpdates must default to true");

            legacy.AutoCheckUpdates = false;
            store.SaveAtomic(legacy);
            SwitcherConfig disabled = store.Load(out warn);
            Assert(!disabled.AutoCheckUpdates, "Explicit AutoCheckUpdates=false must persist");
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

        private static void TestLanguageServerQuotaJsonParse()
        {
            string json = "{\"response\":{\"groups\":[{\"displayName\":\"Gemini Models\",\"description\":\"Models within this group: Gemini Helium, Gemini Hydrogen\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"displayName\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remainingFraction\":0.84630364,\"resetTime\":\"2026-12-27T21:39:50Z\"},{\"bucketId\":\"gemini-5h\",\"displayName\":\"Five Hour Limit Remaining\",\"window\":\"5h\",\"remainingFraction\":0.41521466,\"resetTime\":\"2026-12-21T02:39:50Z\"}]}]}}";
            QuotaSnapshot snap = LanguageServerQuota.ParseLanguageServerQuotaJson(json);
            Assert(snap != null && snap.Groups.Count == 1, "Parsed snapshot must contain 1 group");
            QuotaGroup g = snap.Groups[0];
            AssertEqual("Gemini Models", g.Name, "Group displayName mismatch");
            Assert(g.Buckets.Count == 2, "Group must contain 2 buckets");
            AssertEqual("weekly", g.Buckets[0].Window, "Bucket window mismatch");
            Assert(Math.Abs(g.Buckets[0].RemainingFraction - 0.84630364) < 1e-9, "Weekly remainingFraction mismatch");
            AssertEqual("2026-12-27T21:39:50Z", g.Buckets[0].ResetTime, "Reset time mismatch");
            AssertEqual("gemini-5h", g.Buckets[1].Id, "Bucket id mismatch");
            Assert(Math.Abs(g.Buckets[1].RemainingFraction - 0.41521466) < 1e-9, "5h remainingFraction mismatch");

            QuotaSnapshot flat = LanguageServerQuota.ParseLanguageServerQuotaJson("{\"groups\":[{\"displayName\":\"G\",\"buckets\":[{\"window\":\"5h\",\"remainingFraction\":0.5}]}]}");
            Assert(flat != null && flat.Groups.Count == 1 && flat.Groups[0].Buckets.Count == 1, "Flat groups shape must parse");
            AssertEqual("5h", flat.Groups[0].Buckets[0].Name, "Empty displayName must fall back to window");

            Assert(LanguageServerQuota.ParseLanguageServerQuotaJson("not json") == null, "Invalid JSON must return null");
            Assert(LanguageServerQuota.ParseLanguageServerQuotaJson("") == null, "Empty JSON must return null");
            Assert(LanguageServerQuota.ParseLanguageServerQuotaJson("{\"response\":{}}") == null, "Missing groups must return null");
            QuotaSnapshot empty = LanguageServerQuota.ParseLanguageServerQuotaJson("{\"response\":{\"groups\":[]}}");
            Assert(empty != null && empty.Groups.Count == 0, "Empty groups must return empty snapshot");
        }

        private static void TestPreserveAvailableModels(string root)
        {
            string dir = NewSubDir(root, "quota-models-preserve");
            var store = new ProfileStore(dir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            ProfileItem p = store.AddProfile(cfg, "Work", "", "#10B981");
            p.Quota = new QuotaSnapshot
            {
                UpdatedAt = DateTime.UtcNow.ToString("o"),
                AvailableModels = new List<string> { "Gemini Helium", "Gemini Hydrogen" }
            };
            store.SaveAtomic(cfg);

            var fresh = new QuotaSnapshot { UpdatedAt = DateTime.UtcNow.ToString("o") };
            QuotaService.PreserveAvailableModels(store, p.Id, fresh);
            Assert(fresh.AvailableModels.Count == 2 && fresh.AvailableModels[0] == "Gemini Helium", "Previous models must be preserved");

            var withModels = new QuotaSnapshot { AvailableModels = new List<string> { "Gemini Helium", "Gemini Hydrogen", "Claude Sonnet" } };
            QuotaService.PreserveAvailableModels(store, p.Id, withModels);
            Assert(withModels.AvailableModels.Count == 3, "Existing models in fallback snapshot must not be overwritten");
        }

        private static void TestLanguageServerExeDiscovery(string root)
        {
            string fakeDir = NewSubDir(root, "ag-install");
            string fakeExe = Path.Combine(fakeDir, "Antigravity.exe");
            File.WriteAllText(fakeExe, "stub", Encoding.UTF8);
            Assert(LanguageServerQuota.FindLanguageServerExe(fakeExe, false) == null, "Missing language_server.exe must return null");

            string binDir = Path.Combine(Path.Combine(fakeDir, "resources"), "bin");
            Directory.CreateDirectory(binDir);
            string lsPath = Path.Combine(binDir, "language_server.exe");
            File.WriteAllText(lsPath, "stub", Encoding.UTF8);
            AssertEqual(Path.GetFullPath(lsPath), LanguageServerQuota.FindLanguageServerExe(fakeExe, false), "language_server.exe under resources/bin must be found");
        }

        private static void TestLanguageServerProfileMatch(string root)
        {
            Assert(!LanguageServerQuota.CommandLineIsMainAntigravityInstance("\"C:\\app\\Antigravity.exe\" --type=renderer"), "Chromium child must not be a main instance");
            Assert(!LanguageServerQuota.CommandLineIsMainAntigravityInstance("Antigravity.exe --import=file:///C:/x/register_loader.js main.mjs"), "Sidecar helper must not be a main instance");
            Assert(LanguageServerQuota.CommandLineIsMainAntigravityInstance("C:\\app\\Antigravity.exe"), "Main instance must be recognized");
            Assert(LanguageServerQuota.CommandLineIsMainAntigravityInstance("C:\\app\\Antigravity.exe --user-data-dir=\"C:\\data\\profiles\\account-3\""), "Main instance with user-data-dir must be recognized");

            string expected = Path.Combine(Path.Combine(root, "profiles"), "account-3");
            var sidecarOnly = new List<string> { "Antigravity.exe --import=file:///C:/x/register_loader.js main.mjs" };
            bool? sidecarDefault = LanguageServerQuota.DoesCommandLinesUseProfile(sidecarOnly, "C:\\default-dir", true);
            Assert(sidecarDefault.HasValue && !sidecarDefault.Value, "Sidecar helper alone must not match the default profile");

            var mainDefault = new List<string> { "C:\\app\\Antigravity.exe --type=gpu-process", "C:\\app\\Antigravity.exe" };
            bool? def = LanguageServerQuota.DoesCommandLinesUseProfile(mainDefault, "C:\\default-dir", true);
            Assert(def.HasValue && def.Value, "Main instance without user-data-dir must match the default profile");

            var mainIsolated = new List<string> { "C:\\app\\Antigravity.exe --user-data-dir=\"" + expected + "\"" };
            bool? iso = LanguageServerQuota.DoesCommandLinesUseProfile(mainIsolated, expected, false);
            Assert(iso.HasValue && iso.Value, "Matching user-data-dir must match the isolated profile");

            var mainOther = new List<string> { "C:\\app\\Antigravity.exe --user-data-dir=\"C:\\data\\profiles\\other\"" };
            bool? other = LanguageServerQuota.DoesCommandLinesUseProfile(mainOther, expected, false);
            Assert(other.HasValue && !other.Value, "Different user-data-dir must not match");

            Assert(!LanguageServerQuota.DoesCommandLinesUseProfile(null, expected, false).HasValue, "Null command lines must return null");
        }

        private static void TestLanguageServerSameAccountMatch(string root)
        {
            string defaultDir = NewSubDir(root, "samematch-default");
            string isolatedDir = NewSubDir(root, "samematch-isolated");
            string otherDir = NewSubDir(root, "samematch-other");
            File.WriteAllText(Path.Combine(defaultDir, "app_storage.json"),
                "{\"agy.onboarding.lastLoginUsername\":\"alpha@example.com\",\"other\":\"x\"}",
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(isolatedDir, "app_storage.json"),
                "{\"agy.onboarding.lastLoginUsername\":\"beta@example.com\"}",
                new UTF8Encoding(false));
            // otherDir intentionally has no app_storage.json

            var mainDefault = new List<string>
            {
                "C:\\app\\Antigravity.exe --type=renderer --user-data-dir=\"C:\\Users\\x\\AppData\\Roaming\\Antigravity\"",
                "C:\\app\\Antigravity.exe"
            };
            var mainIsolated = new List<string> { "C:\\app\\Antigravity.exe --user-data-dir=\"" + isolatedDir + "\"" };
            var mainNoEmail = new List<string> { "C:\\app\\Antigravity.exe --user-data-dir=\"" + otherDir + "\"" };

            AssertEqual(defaultDir, LanguageServerQuota.GetDataDirFromMainCommandLine("C:\\app\\Antigravity.exe", defaultDir),
                "Main instance without --user-data-dir must map to the default data dir");
            AssertEqual(Path.GetFullPath(isolatedDir), LanguageServerQuota.GetDataDirFromMainCommandLine("C:\\app\\Antigravity.exe --user-data-dir=\"" + isolatedDir + "\"", defaultDir),
                "Main instance with --user-data-dir must map to that dir");
            Assert(LanguageServerQuota.GetDataDirFromMainCommandLine("C:\\app\\Antigravity.exe --type=gpu-process", defaultDir) == null,
                "Chromium child must not map to a data dir");

            Assert(LanguageServerQuota.AllRunningInstancesSignedInAs(mainDefault, defaultDir, "alpha@example.com"),
                "Running default instance signed in with the target e-mail must match");
            Assert(LanguageServerQuota.AllRunningInstancesSignedInAs(mainDefault, defaultDir, "ALPHA@EXAMPLE.COM"),
                "E-mail match must be case-insensitive");
            Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(mainDefault, defaultDir, "beta@example.com"),
                "Different signed-in e-mail must not match");
            Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(mainDefault, defaultDir, ""),
                "Empty target e-mail must never match");
            Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(null, defaultDir, "alpha@example.com"),
                "Failed command-line query must not match");
            Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(mainNoEmail, defaultDir, "alpha@example.com"),
                "Running instance without readable app_storage.json must not match");

            var mixed = new List<string>(mainDefault);
            mixed.Add(mainIsolated[0]);
            Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(mixed, defaultDir, "alpha@example.com"),
                "Mixed accounts across running instances must not match");

            // C1 regression test: poisoned default app_storage.json matching quotaswap.marker MUST NOT match!
            string storeDir = NewSubDir(root, "samematch-store");
            var markerStore = new ProfileStore(storeDir);
            DateTime writeUtc = File.GetLastWriteTimeUtc(Path.Combine(defaultDir, "app_storage.json"));
            QuotaService.PersistQuotaSwapMarker(markerStore, writeUtc);
            try
            {
                Assert(!LanguageServerQuota.AllRunningInstancesSignedInAs(mainDefault, defaultDir, "alpha@example.com", markerStore),
                    "Default app_storage.json matching quotaswap.marker must NEVER be trusted");
            }
            finally
            {
                QuotaService.LastQuotaSwapDefaultStorageWriteUtc = DateTime.MinValue;
            }
        }

        private static void TestLanguageServerTempPidRegistry(string root)
        {
            string regRoot = NewSubDir(root, "templs-reg");
            int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            long ticks;
            using (var self = System.Diagnostics.Process.GetCurrentProcess())
            {
                ticks = self.StartTime.ToUniversalTime().Ticks;
            }

            string regPath = LanguageServerQuota.GetTempPidRegistryPath(regRoot);
            Assert(regPath.EndsWith("templs.pids", StringComparison.OrdinalIgnoreCase), "Temp PID registry file name mismatch");

            LanguageServerQuota.RegisterTempPid(regRoot, pid, ticks);
            LanguageServerQuota.RegisterTempPid(regRoot, 2147483646, ticks);
            HashSet<int> loaded = LanguageServerQuota.LoadTempPids(regRoot);
            Assert(loaded.Contains(pid), "Alive registered temp PID must be loaded");
            Assert(!loaded.Contains(2147483646), "Non-existent PID must be ignored by LoadTempPids");

            string staleRoot = NewSubDir(root, "templs-reg-stale");
            LanguageServerQuota.RegisterTempPid(staleRoot, pid, ticks - TimeSpan.TicksPerMinute);
            Assert(!LanguageServerQuota.LoadTempPids(staleRoot).Contains(pid), "PID with mismatched start time must be ignored");

            LanguageServerQuota.UnregisterTempPid(regRoot, pid);
            Assert(!LanguageServerQuota.LoadTempPids(regRoot).Contains(pid), "Unregistered PID must no longer be loaded");
            LanguageServerQuota.UnregisterTempPid(regRoot, 2147483646);
            Assert(!File.Exists(regPath), "Registry file must be deleted after last PID is unregistered");
            Assert(LanguageServerQuota.LoadTempPids(regRoot).Count == 0, "Registry must be empty after unregister");

            string gemini = NewSubDir(root, "gemini-dir");
            string oldDir = Path.Combine(gemini, "agy-quota-oldoldold1");
            string newDir = Path.Combine(gemini, "agy-quota-newnewnew1");
            string otherDir = Path.Combine(gemini, "unrelated-dir");
            Directory.CreateDirectory(oldDir);
            Directory.CreateDirectory(newDir);
            Directory.CreateDirectory(otherDir);
            Directory.SetLastWriteTimeUtc(oldDir, DateTime.UtcNow.AddHours(-3));
            int removed = LanguageServerQuota.CleanupStaleQuotaTempDirs(gemini, DateTime.UtcNow.AddHours(-1));
            Assert(removed == 1, "Expected exactly 1 stale temp dir removed, got " + removed);
            Assert(!Directory.Exists(oldDir), "Old agy-quota-* dir must be removed");
            Assert(Directory.Exists(newDir), "Recent agy-quota-* dir must be kept");
            Assert(Directory.Exists(otherDir), "Unrelated dir must be kept");
        }

        private static void TestLanguageServerCappedReadAndConcurrentPidRegistry(string root)
        {
            byte[] small = Encoding.UTF8.GetBytes("{\"ok\":true}");
            bool truncated;
            using (var ms = new MemoryStream(small))
            {
                string read = LanguageServerQuota.ReadStreamCappedUtf8(ms, 64, out truncated);
                Assert(!truncated, "Small payload must not be marked truncated");
                AssertEqual("{\"ok\":true}", read, "Small payload content mismatch");
            }

            byte[] exact = Encoding.UTF8.GetBytes("1234567890");
            using (var ms = new MemoryStream(exact))
            {
                string read = LanguageServerQuota.ReadStreamCappedUtf8(ms, 10, out truncated);
                Assert(!truncated, "Exact-limit payload must not be marked truncated");
                AssertEqual("1234567890", read, "Exact-limit payload content mismatch");
            }

            byte[] oversized = Encoding.UTF8.GetBytes("123456789012345");
            using (var ms = new MemoryStream(oversized))
            {
                string read = LanguageServerQuota.ReadStreamCappedUtf8(ms, 10, out truncated);
                Assert(truncated, "Oversized payload must be marked truncated");
                AssertEqual("1234567890", read, "Truncated payload must stop at maxBytes");
            }

            string regRoot = NewSubDir(root, "templs-reg-concurrent");
            string regPath = LanguageServerQuota.GetTempPidRegistryPath(regRoot);
            var exceptions = new List<Exception>();
            var exLock = new object();
            var regThreads = new List<System.Threading.Thread>();
            for (int t = 0; t < 4; t++)
            {
                int basePid = 100000 + t * 100;
                var th = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        for (int i = 0; i < 15; i++)
                        {
                            LanguageServerQuota.RegisterTempPid(regRoot, basePid + i, 123456L);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (exLock) { exceptions.Add(ex); }
                    }
                });
                regThreads.Add(th);
                th.Start();
            }
            foreach (var th in regThreads) th.Join();
            Assert(exceptions.Count == 0, "Concurrent RegisterTempPid must not throw: " + (exceptions.Count > 0 ? exceptions[0].Message : ""));
            Assert(File.Exists(regPath), "Registry file must exist after concurrent registrations");
            string[] savedLines = File.ReadAllLines(regPath, Encoding.UTF8);
            Assert(savedLines.Length == 60, "Expected all 60 concurrent PID entries persisted, got " + savedLines.Length);

            var unregThreads = new List<System.Threading.Thread>();
            for (int t = 0; t < 4; t++)
            {
                int basePid = 100000 + t * 100;
                var th = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        for (int i = 0; i < 15; i++)
                        {
                            LanguageServerQuota.UnregisterTempPid(regRoot, basePid + i);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (exLock) { exceptions.Add(ex); }
                    }
                });
                unregThreads.Add(th);
                th.Start();
            }
            foreach (var th in unregThreads) th.Join();
            Assert(exceptions.Count == 0, "Concurrent UnregisterTempPid must not throw: " + (exceptions.Count > 0 ? exceptions[0].Message : ""));
            Assert(!File.Exists(regPath), "Registry file should be removed after all concurrent PIDs are unregistered");
        }

        private static void TestNativeProcessEnvBlock()
        {
            var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
            overrides["AGY_TEST_KEY"] = "val1";
            overrides["agy_test_key"] = "val2";
            overrides["AGY_BAD\0KEY"] = "drop";
            overrides["AGY_BAD_VAL"] = "bad\0val";
            string block = NativeProcess.BuildCleanEnvironmentBlockString(overrides);
            Assert(block.Contains("val2\0") && !block.Contains("val1\0"), "Case-duplicate override must deduplicate to one entry");
            Assert(!block.Contains("AGY_BAD"), "Keys/values with embedded NUL must be dropped");
            Assert(block.EndsWith("\0\0"), "Windows Unicode env block must end with double NUL");
            AssertEqual("\"a b\\\"c\\\\\"", NativeProcess.QuoteArg("a b\"c\\"), "Win32 QuoteArg escaping mismatch");
        }

        private static void TestQuotaNonFiniteAndNullSafety()
        {
            var q = new QuotaSnapshot
            {
                Groups = new List<QuotaGroup>
                {
                    null,
                    new QuotaGroup
                    {
                        Name = "G",
                        Buckets = new List<QuotaBucket>
                        {
                            null,
                            new QuotaBucket { Window = "5h", RemainingFraction = double.NaN },
                            new QuotaBucket { Window = "weekly", RemainingFraction = double.PositiveInfinity },
                            new QuotaBucket { Window = "other", RemainingFraction = 0.75 }
                        }
                    }
                }
            };
            string summary = QuotaService.FormatShortSummary(q);
            AssertEqual("other: 75%", summary, "NaN/Infinity/null buckets must be skipped safely");
            string report = QuotaService.FormatDetailedReport(new ProfileItem { Id = "x", Name = "X", Quota = q });
            Assert(!report.Contains("-2147483648"), "NaN must never overflow to int.MinValue");
        }

        private static void TestProfileStoreHardening(string root)
        {
            AssertEqual("con-p", ProfileStore.SanitizeProfileId("CON"), "Reserved device name CON must be suffixed");
            AssertEqual("nul-p", ProfileStore.GenerateProfileId("NUL"), "Reserved device name NUL must be suffixed");

            string roDir = NewSubDir(root, "ps-readonly");
            var store = new ProfileStore(roDir);
            string warn;
            SwitcherConfig cfg = store.LoadReadOnly(out warn);
            Assert(cfg != null && cfg.Profiles.Count == 1, "LoadReadOnly must return default config");
            Assert(!File.Exists(store.ConfigPath), "LoadReadOnly must never create profiles.json");

            // Empty JSON object "{}" must be rejected as Corrupt and recover from backup
            string emptyJsonDir = NewSubDir(root, "ps-empty-json");
            var emptyStore = new ProfileStore(emptyJsonDir);
            SwitcherConfig seed = emptyStore.Load(out warn);
            emptyStore.AddProfile(seed, "SavedAcct", "", "#10B981");
            emptyStore.SaveAtomic(seed); // ensures .bak has valid SavedAcct
            File.WriteAllText(emptyStore.ConfigPath, "{}", new UTF8Encoding(false));
            SwitcherConfig recovered = emptyStore.Load(out warn);
            Assert(emptyStore.FindById(recovered, "savedacct") != null, "Empty {} profiles.json must trigger .bak recovery");

            // Switch journal envelope metadata round-trip + legacy check
            string sjPath = Path.Combine(roDir, "switch.pending.dpapi");
            var snap = new List<CredentialEntry> { new CredentialEntry { TargetName = "gemini:antigravity-unified", UserName = "u", Persist = 2, Blob = new byte[] { 1, 2, 3 } } };
            CredentialVault.SaveSwitchJournalAtomic(sjPath, "default", "acct-2", snap);
            string prevOut, targetOut;
            List<CredentialEntry> loaded;
            Assert(CredentialVault.LoadSwitchJournal(sjPath, out prevOut, out targetOut, out loaded), "Envelope flag must be true");
            AssertEqual("default", prevOut, "Switch journal previousActiveId mismatch");
            AssertEqual("acct-2", targetOut, "Switch journal targetId mismatch");
            Assert(loaded != null && loaded.Count == 1, "Switch journal entries mismatch");
            CredentialVault.ClearEntriesInMemory(loaded);
            File.Delete(sjPath);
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
            string mcpCfgPath = Path.Combine(targetDir, "mcp_config.json");
            string launcherCfgPath = Path.Combine(targetDir, "launcher-config.json");
            Assert(File.Exists(mcpCfgPath), "mcp_config.json must be generated");
            Assert(File.Exists(launcherCfgPath), "launcher-config.json must be generated");
            string mcpCfgText = File.ReadAllText(mcpCfgPath, Encoding.UTF8);
            string launcherCfgText = File.ReadAllText(launcherCfgPath, Encoding.UTF8);
            Assert(mcpCfgText.Contains("mcp_server.js"), "mcp_config.json must reference mcp_server.js");
            Assert(launcherCfgText.Contains("Antigravity Switcher.exe"), "launcher-config.json must reference executable");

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

        private static string GetArgValue(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.Ordinal)) return args[i + 1];
            }
            return "";
        }

        private static void WriteHttpResponse(NetworkStream stream, int statusCode, string reason, string jsonBody)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody ?? "");
            string header =
                "HTTP/1.1 " + statusCode + " " + reason + "\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                "Content-Length: " + bodyBytes.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0) stream.Write(bodyBytes, 0, bodyBytes.Length);
            stream.Flush();
        }

        private static int RunStubLanguageServer(string[] args)
        {
            string version = GetArgValue(args, "--override_ide_version");
            string appDataDir = GetArgValue(args, "--app_data_dir");
            string csrf = Environment.GetEnvironmentVariable("ANTIGRAVITY_SERVER_CSRF_TOKEN") ?? "";
            string bootstrap = Environment.GetEnvironmentVariable("AGY_REQUIRE_AUTHENTICATED_UI_BOOTSTRAP") ?? "";

            Guid parsedCsrf;
            if (!Guid.TryParse(csrf, out parsedCsrf)) return 11;
            if (bootstrap != "1") return 12;
            if (!appDataDir.StartsWith("agy-quota-", StringComparison.Ordinal)) return 13;
            foreach (string a in args)
            {
                if (a != null && a.IndexOf(csrf, StringComparison.OrdinalIgnoreCase) >= 0) return 14;
            }

            if (version == "1.0.2")
            {
                return 42;
            }

            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Console.Error.WriteLine("listening on random port at 1 for HTTPS");
                Console.Error.WriteLine("listening on random port at " + port + " for HTTP");
                Console.Error.Flush();

                IAsyncResult ar = listener.BeginAcceptTcpClient(null, null);
                if (!ar.AsyncWaitHandle.WaitOne(10000)) return 15;
                using (TcpClient client = listener.EndAcceptTcpClient(ar))
                using (NetworkStream stream = client.GetStream())
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    var raw = new List<byte>();
                    byte[] buf = new byte[4096];
                    int headerEnd = -1;
                    while (raw.Count < 65536)
                    {
                        int n = stream.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        for (int i = 0; i < n; i++) raw.Add(buf[i]);
                        byte[] arr = raw.ToArray();
                        for (int i = 0; i <= arr.Length - 4; i++)
                        {
                            if (arr[i] == 13 && arr[i + 1] == 10 && arr[i + 2] == 13 && arr[i + 3] == 10)
                            {
                                headerEnd = i + 4;
                                break;
                            }
                        }
                        if (headerEnd >= 0) break;
                    }
                    if (headerEnd < 0) return 16;

                    byte[] allBytes = raw.ToArray();
                    string headerText = Encoding.ASCII.GetString(allBytes, 0, headerEnd);
                    string[] headerLines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    string reqLine = headerLines.Length > 0 ? headerLines[0] : "";
                    string gotCsrf = "";
                    int contentLength = 0;
                    foreach (string hl in headerLines)
                    {
                        int colon = hl.IndexOf(':');
                        if (colon <= 0) continue;
                        string key = hl.Substring(0, colon).Trim();
                        string val = hl.Substring(colon + 1).Trim();
                        if (string.Equals(key, "x-codeium-csrf-token", StringComparison.OrdinalIgnoreCase)) gotCsrf = val;
                        else if (string.Equals(key, "content-length", StringComparison.OrdinalIgnoreCase)) int.TryParse(val, out contentLength);
                    }

                    int alreadyBody = allBytes.Length - headerEnd;
                    var bodyStream = new MemoryStream();
                    if (alreadyBody > 0) bodyStream.Write(allBytes, headerEnd, alreadyBody);
                    while (bodyStream.Length < contentLength && bodyStream.Length < 65536)
                    {
                        int n = stream.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        bodyStream.Write(buf, 0, n);
                    }
                    string bodyText = Encoding.UTF8.GetString(bodyStream.ToArray());

                    if (!reqLine.StartsWith("POST /exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary ", StringComparison.Ordinal))
                    {
                        WriteHttpResponse(stream, 400, "Bad Request", "{\"error\":\"bad path\"}");
                        return 0;
                    }
                    if (!string.Equals(gotCsrf, csrf, StringComparison.Ordinal))
                    {
                        WriteHttpResponse(stream, 400, "Bad Request", "{\"error\":\"bad csrf\"}");
                        return 0;
                    }
                    if (bodyText.IndexOf("\"forceRefresh\":true", StringComparison.Ordinal) < 0)
                    {
                        WriteHttpResponse(stream, 400, "Bad Request", "{\"error\":\"bad body\"}");
                        return 0;
                    }

                    if (version == "1.0.1")
                    {
                        WriteHttpResponse(stream, 401, "Unauthorized", "{\"error\":\"unauthorized\"}");
                        return 0;
                    }

                    string okJson = "{\"response\":{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"b-5h\",\"displayName\":\"Five Hour\",\"window\":\"5h\",\"remainingFraction\":0.72,\"resetTime\":\"2026-12-23T00:00:00Z\"},{\"bucketId\":\"b-wk\",\"displayName\":\"Weekly\",\"window\":\"weekly\",\"remainingFraction\":0.91,\"resetTime\":\"2026-12-29T00:00:00Z\"}]}]}}";
                    WriteHttpResponse(stream, 200, "OK", okJson);
                    return 0;
                }
            }
            catch
            {
                return 19;
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        private static void TestRunTempLanguageServerQuota(string root)
        {
            string regRoot = NewSubDir(root, "templs-reg");
            string geminiRoot = NewSubDir(root, "templs-gemini");
            string stubExe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string regPath = LanguageServerQuota.GetTempPidRegistryPath(regRoot);

            string err;
            QuotaSnapshot ok = LanguageServerQuota.RunTempLanguageServerQuota(stubExe, "1.0.0", regRoot, geminiRoot, 10000, out err);
            Assert(ok != null && ok.Groups.Count == 1 && ok.Groups[0].Buckets.Count == 2,
                "Happy-path RunTempLanguageServerQuota failed: " + (err ?? "null"));
            Assert(Math.Abs(ok.Groups[0].Buckets[0].RemainingFraction - 0.72) < 1e-9, "5h bucket mismatch");
            Assert(Math.Abs(ok.Groups[0].Buckets[1].RemainingFraction - 0.91) < 1e-9, "Weekly bucket mismatch");
            Assert(!File.Exists(regPath), "Temp PID registry must be cleaned up after success");
            Assert(Directory.GetDirectories(geminiRoot, "agy-quota-*").Length == 0, "Temp agy-quota dir must not remain");

            QuotaSnapshot unauth = LanguageServerQuota.RunTempLanguageServerQuota(stubExe, "1.0.1", regRoot, geminiRoot, 10000, out err);
            Assert(unauth == null && (err ?? "").Contains("HTTP 401"), "Expected HTTP 401 error, got: " + (err ?? "null"));
            Assert(!File.Exists(regPath), "Temp PID registry must be cleaned up after HTTP 401");
            Assert(Directory.GetDirectories(geminiRoot, "agy-quota-*").Length == 0, "Temp agy-quota dir must not remain after HTTP 401");

            QuotaSnapshot exited = LanguageServerQuota.RunTempLanguageServerQuota(stubExe, "1.0.2", regRoot, geminiRoot, 10000, out err);
            Assert(exited == null && (err ?? "").Contains("42"), "Expected exit code 42 error, got: " + (err ?? "null"));
            Assert(!File.Exists(regPath), "Temp PID registry must be cleaned up after early exit");
            Assert(Directory.GetDirectories(geminiRoot, "agy-quota-*").Length == 0, "Temp agy-quota dir must not remain after early exit");
        }

        private static void TestCycle2Regressions(string root)
        {
            // 1. Orphaned profile directory must NOT be reused by AddBlankProfile or AddProfile
            string storeDir = NewSubDir(root, "cycle2-orphan");
            var store = new ProfileStore(storeDir);
            string warn;
            SwitcherConfig cfg = store.Load(out warn);
            string orphanBlank = Path.Combine(store.ProfilesDir, "account-2");
            Directory.CreateDirectory(orphanBlank);
            File.WriteAllText(Path.Combine(orphanBlank, "app_storage.json"), "{\"agy.onboarding.lastLoginUsername\":\"stale@example.com\"}");
            ProfileItem addedBlank = store.AddBlankProfile(cfg);
            Assert(addedBlank.Id != "account-2", "AddBlankProfile must skip orphaned account-2 directory");

            string orphanNamed = Path.Combine(store.ProfilesDir, "work");
            Directory.CreateDirectory(orphanNamed);
            ProfileItem addedNamed = store.AddProfile(cfg, "work", "", "#2563EB");
            Assert(addedNamed.Id != "work", "AddProfile must skip orphaned work directory");

            // 2. ApplyLiveCredentials must reject null and blank TargetName entries BEFORE touching CredMan
            bool threwNull = false;
            try { CredentialVault.ApplyLiveCredentials(new List<CredentialEntry> { null }); }
            catch (InvalidOperationException) { threwNull = true; }
            Assert(threwNull, "ApplyLiveCredentials must reject null entry");

            bool threwBlank = false;
            try { CredentialVault.ApplyLiveCredentials(new List<CredentialEntry> { new CredentialEntry { TargetName = "   " } }); }
            catch (InvalidOperationException) { threwBlank = true; }
            Assert(threwBlank, "ApplyLiveCredentials must reject blank TargetName entry");

            // 3. RollbackFromBackup(expectedActiveProfileId) must reject stale backup with mismatched ActiveProfileId
            string rbDir = NewSubDir(root, "cycle2-rb");
            var rbStore = new ProfileStore(rbDir);
            SwitcherConfig rbCfg = rbStore.Load(out warn);
            rbCfg.Profiles.Add(new ProfileItem { Id = "acct-a", Name = "A" });
            rbCfg.Profiles.Add(new ProfileItem { Id = "acct-b", Name = "B" });
            rbCfg.Profiles.Add(new ProfileItem { Id = "acct-c", Name = "C" });
            rbCfg.ActiveProfileId = "acct-c";
            rbStore.SaveAtomic(rbCfg); // profiles.json = acct-c
            rbCfg.ActiveProfileId = "acct-a";
            rbStore.SaveAtomic(rbCfg); // .bak = acct-c, profiles.json = acct-a
            Assert(!rbStore.RollbackFromBackup("acct-a"), "RollbackFromBackup must refuse backup whose ActiveProfileId != expected");
            Assert(rbStore.TryReloadExisting().ActiveProfileId == "acct-a", "Refused rollback must leave profiles.json unchanged on acct-a");
            Assert(rbStore.RollbackFromBackup("acct-c"), "RollbackFromBackup must succeed when backup matches expectedActiveProfileId");
            Assert(rbStore.TryReloadExisting().ActiveProfileId == "acct-c", "Accepted rollback must restore acct-c on disk");

            // 4. RecoverPendingSwitchUnderLock must defer when ActiveProfileId matches neither target nor previousActiveId
            string sjDir = NewSubDir(root, "cycle2-sj");
            var sjStore = new ProfileStore(sjDir);
            SwitcherConfig sjCfg = sjStore.Load(out warn);
            sjCfg.Profiles.Add(new ProfileItem { Id = "acct-a", Name = "A" });
            sjCfg.Profiles.Add(new ProfileItem { Id = "acct-b", Name = "B" });
            sjCfg.Profiles.Add(new ProfileItem { Id = "acct-c", Name = "C" });
            sjCfg.ActiveProfileId = "acct-c";
            sjStore.SaveAtomic(sjCfg);
            string sjPath = Program.GetSwitchJournalPath(sjStore);
            CredentialVault.SaveSwitchJournalAtomic(sjPath, "acct-a", "acct-b", new List<CredentialEntry>());
            Assert(!Program.RecoverPendingSwitchUnderLock(sjStore), "Must defer recovery on ActiveProfileId mismatch (acct-c vs prev=acct-a, target=acct-b)");
            Assert(File.Exists(sjPath), "Deferred switch journal must stay on disk");

            sjCfg.ActiveProfileId = "acct-b";
            sjStore.SaveAtomic(sjCfg);
            Assert(Program.RecoverPendingSwitchUnderLock(sjStore), "Must clear committed journal when ActiveProfileId == targetId");
            Assert(!File.Exists(sjPath), "Committed switch journal must be removed");

            // 5. Duplicate/quoted/empty --user-data-dir & relative/drive-relative paths must fail closed
            string validDir = NewSubDir(root, "cycle2-udd");
            string dupCmd = "\"C:\\Apps\\Antigravity\\Antigravity.exe\" --user-data-dir=\"" + validDir + "\" --user-data-dir=\"" + validDir + "\"";
            Assert(LanguageServerQuota.DoesCommandLinesUseProfile(new[] { dupCmd }, validDir, false) == false, "Duplicate --user-data-dir must be rejected");
            Assert(LanguageServerQuota.GetDataDirFromMainCommandLine(dupCmd, validDir) == null, "GetDataDirFromMainCommandLine must reject duplicates");
            string quotedFlagCmd = "\"C:\\Apps\\Antigravity\\Antigravity.exe\" \"--user-data-dir=" + validDir + "\"";
            Assert(LanguageServerQuota.DoesCommandLinesUseProfile(new[] { quotedFlagCmd }, validDir, false) == false, "Whole-flag quoted --user-data-dir must fail closed");
            string quotedSeparateCmd = "\"C:\\Apps\\Antigravity\\Antigravity.exe\" \"--user-data-dir\" \"" + validDir + "\"";
            Assert(LanguageServerQuota.DoesCommandLinesUseProfile(new[] { quotedSeparateCmd }, validDir, true) == false, "Quoted flag name --user-data-dir must fail closed");
            Assert(LanguageServerQuota.GetDataDirFromMainCommandLine(quotedSeparateCmd, validDir) == null, "GetDataDirFromMainCommandLine must reject quoted flag name");
            string relCmd = "\"C:\\Apps\\Antigravity\\Antigravity.exe\" --user-data-dir=relative\\dir";
            Assert(LanguageServerQuota.GetDataDirFromMainCommandLine(relCmd, validDir) == null, "Relative --user-data-dir must be rejected");
            Assert(LanguageServerQuota.DoesCommandLinesUseProfile(new[] { relCmd }, validDir, false) == false, "Relative --user-data-dir must return false");
            string driveRelCmd = "\"C:\\Apps\\Antigravity\\Antigravity.exe\" --user-data-dir=\\Antigravity";
            Assert(LanguageServerQuota.GetDataDirFromMainCommandLine(driveRelCmd, validDir) == null, "Drive-relative --user-data-dir must be rejected");

            // 5b. Normalize duplicate 64-char IDs must stay distinct after SanitizeProfileId
            string longId = new string('a', 64);
            string dupNormDir = NewSubDir(root, "cycle4-norm");
            var dupStore = new ProfileStore(dupNormDir);
            var dupCfg = new SwitcherConfig
            {
                ActiveProfileId = "default",
                Profiles = new List<ProfileItem>
                {
                    new ProfileItem { Id = "default", Name = "Default", IsDefaultSystemProfile = true },
                    new ProfileItem { Id = longId, Name = "Long 1" },
                    new ProfileItem { Id = longId, Name = "Long 2" }
                }
            };
            dupStore.SaveAtomic(dupCfg);
            SwitcherConfig reloadedDup = dupStore.TryReloadExisting();
            Assert(reloadedDup.Profiles.Count == 3, "All 3 profiles must survive Normalize");
            string s1 = ProfileStore.SanitizeProfileId(reloadedDup.Profiles[1].Id);
            string s2 = ProfileStore.SanitizeProfileId(reloadedDup.Profiles[2].Id);
            Assert(!string.Equals(s1, s2, StringComparison.OrdinalIgnoreCase), "Duplicate 64-char IDs must not collide after SanitizeProfileId");
            Assert(reloadedDup.Profiles[1].Id.Length <= 64 && reloadedDup.Profiles[2].Id.Length <= 64, "Normalized IDs must stay <= 64 chars");

            // 6. Portable replace script includes PS 2.0-compatible SHA-256 helper and reparse-safe cleanup
            string psScript = UpdateChecker.BuildPortableReplaceScriptFromEnv();
            Assert(psScript.Contains("Get-AgySha256") && psScript.Contains("$sha.Clear()") && psScript.Contains("$fs.Close()"), "Portable replace script must include PS 2.0-safe Get-AgySha256");
            Assert(psScript.Contains("Test-HasReparsePoint"), "Portable replace script must include Test-HasReparsePoint guard");
            Assert(!psScript.Contains("$sha.Dispose()"), "Portable replace script must not call $sha.Dispose() on PS 2.0");
        }
    }
}
