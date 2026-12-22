using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AntigravitySwitcher
{
    internal sealed class ProfileStore
    {
        private readonly string _rootDir;
        private readonly string _profilesDir;
        private readonly string _configPath;
        private readonly string _backupPath;
        private readonly string _lockPath;
        private readonly object _syncRoot = new object();
        private readonly JavaScriptSerializer _serializer;

        public string RootDir { get { return _rootDir; } }
        public string ProfilesDir { get { return _profilesDir; } }
        public string ConfigPath { get { return _configPath; } }
        public string BackupPath { get { return _backupPath; } }
        public string LockPath { get { return _lockPath; } }

        public ProfileStore()
            : this(GetDefaultRootDir())
        {
        }

        public ProfileStore(string rootDir)
        {
            _rootDir = Path.GetFullPath(rootDir);
            _profilesDir = Path.Combine(_rootDir, "profiles");
            _configPath = Path.Combine(_rootDir, "profiles.json");
            _backupPath = Path.Combine(_rootDir, "profiles.json.bak");
            _lockPath = Path.Combine(_rootDir, "switcher.agylock");
            _serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        }

        public static string GetDefaultRootDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "AntigravitySwitcher");
        }

        public static string GetDefaultAntigravityDataDir()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "Antigravity");
        }

        public void EnsureDirectories()
        {
            Directory.CreateDirectory(_rootDir);
            Directory.CreateDirectory(_profilesDir);
        }

        public string GetProfileDataDir(ProfileItem profile)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (profile.IsDefaultSystemProfile)
            {
                return GetDefaultAntigravityDataDir();
            }
            string safeId = SanitizeProfileId(profile.Id);
            return Path.Combine(_profilesDir, safeId);
        }

        public DateTime GetConfigWriteTimeUtc()
        {
            try
            {
                return File.Exists(_configPath) ? File.GetLastWriteTimeUtc(_configPath) : DateTime.MinValue;
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>
        /// Best-effort read of the current profiles.json on disk without modifying files on failure.
        /// Used by the GUI to stay synchronized with external updates (plugin / --switch / --sync-all).
        /// </summary>
        public SwitcherConfig TryReloadExisting()
        {
            lock (_syncRoot)
            {
                if (!File.Exists(_configPath)) return null;
                SwitcherConfig cfg = TryLoadFile(_configPath);
                return cfg != null ? Normalize(cfg) : null;
            }
        }

        private enum LoadStatus { Ok, Missing, IoError, Corrupt }

        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        /// <summary>
        /// Strictly read-only load (never writes profiles.json or .bak). Used by --list / --status.
        /// </summary>
        public SwitcherConfig LoadReadOnly(out string warningMessage)
        {
            warningMessage = null;
            lock (_syncRoot)
            {
                LoadStatus mainStatus;
                SwitcherConfig config = TryLoadFile(_configPath, out mainStatus);
                if (mainStatus == LoadStatus.Ok && config != null) return Normalize(config);

                LoadStatus bakStatus;
                SwitcherConfig recovered = TryLoadFile(_backupPath, out bakStatus);
                if (bakStatus == LoadStatus.Ok && recovered != null)
                {
                    warningMessage = I18n.T(
                        "فایل تنظیمات اصلی در دسترس نبود و موقتاً از نسخهٔ پشتیبان خوانده شد.",
                        "Main config file could not be read; temporarily reading from backup."
                    );
                    return Normalize(recovered);
                }

                if (mainStatus == LoadStatus.IoError || bakStatus == LoadStatus.IoError)
                {
                    warningMessage = I18n.T(
                        "فایل تنظیمات به‌صورت موقت قفل یا غیرقابل خواندن است.",
                        "Config file is temporarily locked or unreadable."
                    );
                }
                return CreateDefaultConfig();
            }
        }

        public SwitcherConfig Load(out string warningMessage)
        {
            warningMessage = null;
            lock (_syncRoot)
            {
                EnsureDirectories();

                LoadStatus mainStatus;
                SwitcherConfig config = TryLoadFile(_configPath, out mainStatus);
                if (mainStatus == LoadStatus.Ok && config != null)
                {
                    return Normalize(config);
                }

                // Never overwrite profiles.json or .bak on transient IO / access-denied errors!
                if (mainStatus == LoadStatus.IoError)
                {
                    LoadStatus bakStatusOnIo;
                    SwitcherConfig bakOnIo = TryLoadFile(_backupPath, out bakStatusOnIo);
                    warningMessage = I18n.T(
                        "فایل تنظیمات اصلی موقتاً قفل یا غیرقابل خواندن است؛ برای جلوگیری از آسیب به داده، هیچ فایلی بازنویسی نشد.",
                        "Main config file is temporarily locked or unreadable; no files were overwritten to preserve your data."
                    );
                    return (bakStatusOnIo == LoadStatus.Ok && bakOnIo != null) ? Normalize(bakOnIo) : CreateDefaultConfig();
                }

                LoadStatus bakStatus;
                SwitcherConfig recovered = TryLoadFile(_backupPath, out bakStatus);
                if (bakStatus == LoadStatus.Ok && recovered != null)
                {
                    if (mainStatus == LoadStatus.Corrupt)
                    {
                        PreserveCorruptCopy(_configPath);
                        warningMessage = I18n.T(
                            "فایل تنظیمات آسیب دیده بود و از آخرین نسخهٔ پشتیبان بازیابی شد.",
                            "Config file was corrupted and has been restored from the latest backup."
                        );
                    }
                    else
                    {
                        warningMessage = I18n.T(
                            "فایل تنظیمات اصلی پیدا نشد و از نسخهٔ پشتیبان بازیابی شد.",
                            "Main config file was missing and has been restored from backup."
                        );
                    }
                    // Keep the valid backup file intact (do NOT replace .bak with the corrupt _configPath!)
                    SaveAtomicCore(recovered, false);
                    return Normalize(recovered);
                }

                if (bakStatus == LoadStatus.IoError)
                {
                    warningMessage = I18n.T(
                        "نسخهٔ پشتیبان تنظیمات موقتاً قفل یا غیرقابل خواندن است؛ برای حفظ اطلاعات، تنظیمات بازنشانی نشد.",
                        "Backup config file is temporarily locked or unreadable; configuration was not reset."
                    );
                    return CreateDefaultConfig();
                }

                if (mainStatus == LoadStatus.Corrupt)
                {
                    PreserveCorruptCopy(_configPath);
                    warningMessage = I18n.T(
                        "فایل تنظیمات قابل خواندن نبود و یک تنظیمات پیش‌فرض جدید ساخته شد.",
                        "Config file could not be read and a fresh default configuration was created."
                    );
                }
                SwitcherConfig fresh = CreateDefaultConfig();
                SaveAtomic(fresh);
                return fresh;
            }
        }

        private static void PreserveCorruptCopy(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string corruptCopy = path + ".corrupt." + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                File.Copy(path, corruptCopy, true);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Reads ONLY the non-secret "agy.onboarding.lastLoginUsername" key from each profile's
        /// app_storage.json so the UI can show Antigravity's own Gmail display name automatically.
        /// Never overwrites an existing email for inactive profiles or when agy.exe touches the
        /// default system app_storage.json during another account's session or QuotaSwap.
        /// Never reads any token, cookie, or auth field.
        /// </summary>
        public bool RefreshAccountEmails(SwitcherConfig config)
        {
            SwitcherConfig updated = config;
            return RefreshAccountEmailsLocked(ref updated, GetDefaultAntigravityDataDir(), 250);
        }

        public bool RefreshAccountEmailsLocked(ref SwitcherConfig config, string defaultSystemDataDir, int lockTimeoutMs)
        {
            if (config == null || config.Profiles == null) return false;
            // Fast pre-check without writing so read-only / idle ticks avoid unnecessary locks
            Dictionary<string, string> pendingEmails = DetectAccountEmailUpdates(config, defaultSystemDataDir);
            if (pendingEmails.Count == 0) return false;

            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(_lockPath, lockTimeoutMs))
            {
                if (lockHandle == null) return false;
                SwitcherConfig latest = TryReloadExisting();
                if (latest == null) return false;
                lock (_syncRoot)
                {
                    Dictionary<string, string> verifiedUpdates = DetectAccountEmailUpdates(latest, defaultSystemDataDir);
                    bool changed = false;
                    foreach (ProfileItem p in latest.Profiles)
                    {
                        if (p == null) continue;
                        string newEmail;
                        if (verifiedUpdates.TryGetValue(p.Id, out newEmail) &&
                            !string.Equals(p.AccountEmail, newEmail, StringComparison.Ordinal))
                        {
                            p.AccountEmail = newEmail;
                            p.Name = newEmail;
                            changed = true;
                        }
                    }
                    if (changed)
                    {
                        try
                        {
                            SaveAtomic(latest);
                            config = latest;
                        }
                        catch
                        {
                            return false;
                        }
                    }
                    return changed;
                }
            }
        }

        public bool RefreshAccountEmails(SwitcherConfig config, string defaultSystemDataDir)
        {
            if (config == null || config.Profiles == null) return false;
            lock (_syncRoot)
            {
                Dictionary<string, string> updates = DetectAccountEmailUpdates(config, defaultSystemDataDir);
                bool changed = false;
                foreach (ProfileItem p in config.Profiles)
                {
                    if (p == null) continue;
                    string newEmail;
                    if (updates.TryGetValue(p.Id, out newEmail) &&
                        !string.Equals(p.AccountEmail, newEmail, StringComparison.Ordinal))
                    {
                        p.AccountEmail = newEmail;
                        p.Name = newEmail;
                        changed = true;
                    }
                }
                if (changed)
                {
                    try { SaveAtomic(config); } catch { }
                }
                return changed;
            }
        }

        private Dictionary<string, string> DetectAccountEmailUpdates(SwitcherConfig config, string defaultSystemDataDir)
        {
            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (config == null || config.Profiles == null) return updates;

            bool quotaSwapActive = QuotaService.IsQuotaSwapInProgress || QuotaService.HasPendingJournal(this);
            DateTime quotaSwapTouchedUtc = QuotaService.GetEffectiveQuotaSwapDefaultStorageWriteUtc(this);

            foreach (ProfileItem p in config.Profiles)
            {
                if (p == null) continue;
                bool isActive = string.Equals(p.Id, config.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
                bool hasKnownEmail = !string.IsNullOrWhiteSpace(p.AccountEmail);

                // 1. External CLI tools (e.g. agy.exe) always write into the default system app_storage.json.
                //    Never read it for the default profile unless the default profile is actually active.
                if (p.IsDefaultSystemProfile && !isActive) continue;

                // 2. Never overwrite an already-known display email for any inactive profile.
                if (hasKnownEmail && !isActive) continue;

                // 3. Never trust default app_storage.json while QuotaSwap is running or pending recovery.
                if (p.IsDefaultSystemProfile && quotaSwapActive) continue;

                string dataDir = p.IsDefaultSystemProfile ? defaultSystemDataDir : GetProfileDataDir(p);
                DateTime storageWriteUtc;
                string email = ReadLastLoginUsername(dataDir, out storageWriteUtc);
                if (string.IsNullOrWhiteSpace(email)) continue;

                // 4. Ignore default app_storage.json writes made by QuotaSwap or stale from before switching back.
                if (p.IsDefaultSystemProfile)
                {
                    if (quotaSwapTouchedUtc != DateTime.MinValue && storageWriteUtc == quotaSwapTouchedUtc)
                    {
                        continue;
                    }
                    if (hasKnownEmail && !string.IsNullOrWhiteSpace(p.LastUsedAt))
                    {
                        DateTime lastUsedUtc;
                        if (DateTime.TryParse(
                                p.LastUsedAt,
                                System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                                out lastUsedUtc) &&
                            storageWriteUtc < lastUsedUtc)
                        {
                            continue;
                        }
                    }
                }

                if (!string.Equals(p.AccountEmail, email, StringComparison.Ordinal))
                {
                    updates[p.Id] = email;
                }
            }
            return updates;
        }

        public bool MutateConfigLocked(Action<SwitcherConfig> mutator, int lockTimeoutMs, out SwitcherConfig updatedConfig, out string errorMessage)
        {
            updatedConfig = null;
            errorMessage = null;
            if (mutator == null) throw new ArgumentNullException("mutator");
            using (FileLockHandle lockHandle = ProcessGuard.AcquireLock(_lockPath, lockTimeoutMs))
            {
                if (lockHandle == null)
                {
                    errorMessage = I18n.T(
                        "یک عملیات دیگر در حال انجام است. چند ثانیه بعد دوباره تلاش کنید.",
                        "Another operation is currently in progress. Please try again in a few seconds."
                    );
                    return false;
                }
                SwitcherConfig latest = TryReloadExisting();
                if (latest == null)
                {
                    errorMessage = I18n.T("فایل تنظیمات قابل خواندن نبود.", "Could not read profiles.json.");
                    return false;
                }
                mutator(latest);
                SaveAtomic(latest);
                updatedConfig = latest;
                return true;
            }
        }

        private string ReadLastLoginUsername(string profileDataDir, out DateTime writeTimeUtc)
        {
            return ReadLastLoginUsernameFromDir(profileDataDir, out writeTimeUtc);
        }

        /// <summary>
        /// Reads ONLY the non-secret "agy.onboarding.lastLoginUsername" key from a profile data
        /// directory's app_storage.json (the Gmail address Antigravity last signed in with in that
        /// data directory). Returns "" when the file or key is missing or unreadable.
        /// Never reads any token, cookie, or auth field.
        /// </summary>
        internal static string ReadLastLoginUsernameFromDir(string profileDataDir, out DateTime writeTimeUtc)
        {
            writeTimeUtc = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(profileDataDir)) return "";
            string appStoragePath = Path.Combine(profileDataDir, "app_storage.json");
            if (!File.Exists(appStoragePath)) return "";

            try
            {
                writeTimeUtc = File.GetLastWriteTimeUtc(appStoragePath);
                string json = File.ReadAllText(appStoragePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return "";
                var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                var dict = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return "";

                object val;
                if (dict.TryGetValue("agy.onboarding.lastLoginUsername", out val) && val != null)
                {
                    string username = Convert.ToString(val).Trim();
                    // Only accept plausible non-empty account labels (no whitespace/newlines)
                    if (username.Length > 0 && username.Length <= 128 && username.IndexOfAny(new[] { '\r', '\n', '\t' }) < 0)
                    {
                        return username;
                    }
                }
            }
            catch
            {
            }
            return "";
        }

        private SwitcherConfig TryLoadFile(string path)
        {
            LoadStatus status;
            return TryLoadFile(path, out status);
        }

        private SwitcherConfig TryLoadFile(string path, out LoadStatus status)
        {
            if (!File.Exists(path))
            {
                status = LoadStatus.Missing;
                return null;
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        status = LoadStatus.Corrupt;
                        return null;
                    }
                    SwitcherConfig cfg = _serializer.Deserialize<SwitcherConfig>(json);
                    status = cfg != null ? LoadStatus.Ok : LoadStatus.Corrupt;
                    return cfg;
                }
                catch (IOException)
                {
                    if (attempt < 2)
                    {
                        System.Threading.Thread.Sleep(50 * (attempt + 1));
                        continue;
                    }
                    status = LoadStatus.IoError;
                    return null;
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2)
                    {
                        System.Threading.Thread.Sleep(50 * (attempt + 1));
                        continue;
                    }
                    status = LoadStatus.IoError;
                    return null;
                }
                catch
                {
                    status = LoadStatus.Corrupt;
                    return null;
                }
            }
            status = LoadStatus.IoError;
            return null;
        }

        public void SaveAtomic(SwitcherConfig config)
        {
            SaveAtomicCore(config, true);
        }

        private void SaveAtomicCore(SwitcherConfig config, bool updateBackup)
        {
            if (config == null) throw new ArgumentNullException("config");
            lock (_syncRoot)
            {
                EnsureDirectories();
                config = Normalize(config);

                string json = PrettyPrintJson(_serializer.Serialize(config));
                string tempPath = _configPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                bool movedMain = false;

                try
                {
                    using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                    {
                        sw.Write(json);
                        sw.Flush();
                        fs.Flush(true);
                    }

                    // Retry briefly in case another process (e.g. plugin) briefly holds the file open
                    int attempts = 0;
                    while (true)
                    {
                        try
                        {
                            if (!movedMain && File.Exists(_configPath))
                            {
                                File.Replace(tempPath, _configPath, updateBackup ? _backupPath : null, true);
                                movedMain = true;
                            }
                            else if (!movedMain)
                            {
                                File.Move(tempPath, _configPath);
                                movedMain = true;
                            }
                            if (updateBackup && movedMain && !File.Exists(_backupPath))
                            {
                                File.Copy(_configPath, _backupPath, true);
                            }
                            break;
                        }
                        catch (IOException)
                        {
                            attempts++;
                            if (attempts >= 5) throw;
                            System.Threading.Thread.Sleep(60 * attempts);
                        }
                    }
                }
                catch
                {
                    if (!movedMain) TryDeleteFile(tempPath);
                    throw;
                }
            }
        }

        public bool RollbackFromBackup()
        {
            lock (_syncRoot)
            {
                if (!File.Exists(_backupPath)) return false;
                SwitcherConfig backup = TryLoadFile(_backupPath);
                if (backup == null) return false;
                string tempPath = _configPath + ".rollback." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(_backupPath, tempPath, true);
                    if (File.Exists(_configPath))
                    {
                        File.Replace(tempPath, _configPath, null, true);
                    }
                    else
                    {
                        File.Move(tempPath, _configPath);
                    }
                    return true;
                }
                catch
                {
                    TryDeleteFile(tempPath);
                    return false;
                }
            }
        }

        public ProfileItem AddBlankProfile(SwitcherConfig config)
        {
            return AddBlankProfileCore(config, true);
        }

        internal ProfileItem AddBlankProfileNoSave(SwitcherConfig config)
        {
            return AddBlankProfileCore(config, false);
        }

        private ProfileItem AddBlankProfileCore(SwitcherConfig config, bool save)
        {
            lock (_syncRoot)
            {
                int nextNum = config.Profiles.Count + 1;
                string uniqueId = "account-" + nextNum;
                while (FindById(config, uniqueId) != null)
                {
                    nextNum++;
                    uniqueId = "account-" + nextNum;
                }

                string color = Theme.PaletteHexes[(config.Profiles.Count) % Theme.PaletteHexes.Length];
                var item = new ProfileItem
                {
                    Id = uniqueId,
                    Name = I18n.T("اکانت جدید #" + nextNum, "New Account #" + nextNum),
                    AccountEmail = "",
                    Description = "",
                    ColorHex = color,
                    IsDefaultSystemProfile = false,
                    CreatedAt = DateTime.UtcNow.ToString("o"),
                    LastUsedAt = ""
                };

                string dir = GetProfileDataDir(item);
                Directory.CreateDirectory(dir);

                config.Profiles.Add(item);
                if (save) SaveAtomic(config);
                return item;
            }
        }

        public ProfileItem AddProfile(SwitcherConfig config, string name, string description, string colorHex)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException(I18n.T("نام اکانت نمی‌تواند خالی باشد.", "Account name cannot be empty."));

            lock (_syncRoot)
            {
                string baseId = GenerateProfileId(name);
                string uniqueId = baseId;
                int counter = 2;
                while (FindById(config, uniqueId) != null)
                {
                    uniqueId = baseId + "-" + counter;
                    counter++;
                }

                var item = new ProfileItem
                {
                    Id = uniqueId,
                    Name = name.Trim(),
                    Description = (description ?? "").Trim(),
                    ColorHex = IsValidHexColor(colorHex) ? colorHex.Trim() : "#2563EB",
                    IsDefaultSystemProfile = false,
                    CreatedAt = DateTime.UtcNow.ToString("o"),
                    LastUsedAt = ""
                };

                string dir = GetProfileDataDir(item);
                Directory.CreateDirectory(dir);

                config.Profiles.Add(item);
                SaveAtomic(config);
                return item;
            }
        }

        public void UpdateProfile(SwitcherConfig config, string id, string name, string description, string colorHex)
        {
            UpdateProfileCore(config, id, name, description, colorHex, true);
        }

        internal void UpdateProfileNoSave(SwitcherConfig config, string id, string name, string description, string colorHex)
        {
            UpdateProfileCore(config, id, name, description, colorHex, false);
        }

        private void UpdateProfileCore(SwitcherConfig config, string id, string name, string description, string colorHex, bool save)
        {
            lock (_syncRoot)
            {
                ProfileItem item = FindById(config, id);
                if (item == null) throw new InvalidOperationException(I18n.T("پروفایل پیدا نشد.", "Profile not found."));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    item.Name = name.Trim();
                }
                item.Description = (description ?? "").Trim();
                if (IsValidHexColor(colorHex)) item.ColorHex = colorHex.Trim();
                if (save) SaveAtomic(config);
            }
        }

        public void RemoveProfileFromList(SwitcherConfig config, string id, bool deleteFolder)
        {
            RemoveProfileFromListCore(config, id, deleteFolder, true);
        }

        internal void RemoveProfileFromListNoSave(SwitcherConfig config, string id, bool deleteFolder)
        {
            RemoveProfileFromListCore(config, id, deleteFolder, false);
        }

        private void RemoveProfileFromListCore(SwitcherConfig config, string id, bool deleteFolder, bool save)
        {
            lock (_syncRoot)
            {
                ProfileItem item = FindById(config, id);
                if (item == null) throw new InvalidOperationException(I18n.T("پروفایل پیدا نشد.", "Profile not found."));
                if (item.IsDefaultSystemProfile)
                    throw new InvalidOperationException(I18n.T("پروفایل پیش‌فرض سیستم را نمی‌توان حذف کرد.", "The default system profile cannot be removed."));
                if (string.Equals(config.ActiveProfileId, item.Id, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(I18n.T(
                        "برای جلوگیری از تداخل نشست، ابتدا به اکانت دیگری سوییچ کنید و سپس این پروفایل را حذف نمایید.",
                        "To avoid session mismatch, switch to another account first before removing this profile."
                    ));

                string dir = GetProfileDataDir(item);
                config.Profiles.Remove(item);
                if (save) SaveAtomic(config);

                if (deleteFolder && Directory.Exists(dir))
                {
                    // Safety check: only delete directories strictly inside _profilesDir, never following reparse points
                    string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
                    string fullRoot = Path.GetFullPath(_profilesDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (fullDir.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) && !ContainsReparsePoint(fullDir))
                    {
                        Directory.Delete(fullDir, true);
                    }
                }
            }
        }

        internal static bool ContainsReparsePoint(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return true;
                if (!Directory.Exists(path)) return false;
                foreach (string sub in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        public ProfileItem FindById(SwitcherConfig config, string id)
        {
            if (config == null || config.Profiles == null || string.IsNullOrWhiteSpace(id)) return null;
            foreach (ProfileItem p in config.Profiles)
            {
                if (p == null) continue;
                if (string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            return null;
        }

        public static string GenerateProfileId(string name)
        {
            string lower = (name ?? "").Trim().ToLowerInvariant();
            string slug = Regex.Replace(lower, @"[^a-z0-9\-_]+", "-").Trim('-');
            if (slug.Length == 0 || slug.Length > 32)
            {
                if (slug.Length > 32) slug = slug.Substring(0, 32).Trim('-');
                if (slug.Length == 0) slug = "profile-" + DateTime.UtcNow.ToString("HHmmss");
            }
            if (ReservedDeviceNames.Contains(slug)) slug += "-p";
            return slug;
        }

        public static string SanitizeProfileId(string id)
        {
            string clean = Regex.Replace((id ?? "").Trim().ToLowerInvariant(), @"[^a-z0-9\-_]", "");
            if (string.IsNullOrEmpty(clean)) throw new ArgumentException(I18n.T("شناسهٔ پروفایل نامعتبر است.", "Invalid profile ID."));
            if (ReservedDeviceNames.Contains(clean)) clean += "-p";
            return clean;
        }

        private static bool IsValidHexColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return false;
            return Regex.IsMatch(hex.Trim(), "^#[0-9a-fA-F]{6}$");
        }

        private static SwitcherConfig CreateDefaultConfig()
        {
            var cfg = new SwitcherConfig
            {
                SchemaVersion = 1,
                ActiveProfileId = "default",
                MinimizeToTray = true,
                CloseToTray = true,
                Profiles = new List<ProfileItem>
                {
                    new ProfileItem
                    {
                        Id = "default",
                        Name = I18n.T("اکانت فعلی (پیش‌فرض)", "Default Account"),
                        Description = I18n.T("پروفایل اصلی Antigravity در AppData\\Roaming\\Antigravity", "Default Antigravity profile in AppData\\Roaming\\Antigravity"),
                        ColorHex = "#2563EB",
                        IsDefaultSystemProfile = true,
                        CreatedAt = DateTime.UtcNow.ToString("o"),
                        LastUsedAt = DateTime.UtcNow.ToString("o")
                    }
                }
            };
            return cfg;
        }

        private static SwitcherConfig Normalize(SwitcherConfig cfg)
        {
            if (cfg.SchemaVersion <= 0) cfg.SchemaVersion = 1;
            if (cfg.Profiles == null) cfg.Profiles = new List<ProfileItem>();
            cfg.Profiles.RemoveAll(p => p == null);

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasDefault = false;
            foreach (ProfileItem p in cfg.Profiles)
            {
                string candidate = string.IsNullOrWhiteSpace(p.Id)
                    ? "profile-" + Guid.NewGuid().ToString("N").Substring(0, 6)
                    : Regex.Replace(p.Id.Trim().ToLowerInvariant(), @"[^a-z0-9\-_]", "");
                if (string.IsNullOrEmpty(candidate))
                {
                    candidate = "profile-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                }
                if (ReservedDeviceNames.Contains(candidate)) candidate += "-p";
                p.Id = candidate;

                if (seenIds.Contains(p.Id))
                {
                    string baseId = p.Id;
                    int suffix = 2;
                    while (seenIds.Contains(baseId + "-" + suffix)) suffix++;
                    p.Id = baseId + "-" + suffix;
                }
                seenIds.Add(p.Id);

                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Id;
                if (!IsValidHexColor(p.ColorHex)) p.ColorHex = "#2563EB";
                if (p.IsDefaultSystemProfile) hasDefault = true;
            }
            if (!hasDefault)
            {
                ProfileItem def = CreateDefaultConfig().Profiles[0];
                if (seenIds.Contains(def.Id))
                {
                    int suffix = 2;
                    while (seenIds.Contains("default-" + suffix)) suffix++;
                    def.Id = "default-" + suffix;
                }
                cfg.Profiles.Insert(0, def);
            }

            bool activeValid = false;
            if (!string.IsNullOrWhiteSpace(cfg.ActiveProfileId))
            {
                string trimmedActive = cfg.ActiveProfileId.Trim();
                foreach (ProfileItem p in cfg.Profiles)
                {
                    if (string.Equals(p.Id, trimmedActive, StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.ActiveProfileId = p.Id;
                        activeValid = true;
                        break;
                    }
                }
            }
            if (!activeValid)
            {
                ProfileItem fallback = cfg.Profiles[0];
                foreach (ProfileItem p in cfg.Profiles)
                {
                    if (p.IsDefaultSystemProfile)
                    {
                        fallback = p;
                        break;
                    }
                }
                cfg.ActiveProfileId = fallback.Id;
            }
            return cfg;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }

        public static string PrettyPrintJson(string json)
        {
            var sb = new StringBuilder();
            bool inString = false;
            bool escaped = false;
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    sb.Append(ch);
                    inString = !inString;
                    continue;
                }
                if (inString)
                {
                    sb.Append(ch);
                    continue;
                }

                switch (ch)
                {
                    case '{':
                    case '[':
                        {
                            char closeChar = ch == '{' ? '}' : ']';
                            int next = i + 1;
                            while (next < json.Length && char.IsWhiteSpace(json[next])) next++;
                            if (next < json.Length && json[next] == closeChar)
                            {
                                sb.Append(ch).Append(closeChar);
                                i = next;
                            }
                            else
                            {
                                sb.Append(ch);
                                sb.AppendLine();
                                indent++;
                                sb.Append(' ', indent * 2);
                            }
                            break;
                        }
                    case '}':
                    case ']':
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(' ', indent * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
