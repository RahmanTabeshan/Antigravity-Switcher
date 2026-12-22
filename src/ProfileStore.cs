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
            _serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        }

        public static string GetDefaultRootDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                throw new InvalidOperationException("LocalApplicationData directory is unavailable.");
            return Path.Combine(localAppData, "AntigravitySwitcher");
        }

        public static string GetDefaultAntigravityDataDir()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                throw new InvalidOperationException("ApplicationData directory is unavailable.");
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
                LoadStatus status;
                SwitcherConfig cfg = TryLoadFile(_configPath, out status);
                return (status == LoadStatus.Ok && cfg != null) ? Normalize(cfg) : null;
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

        internal bool RefreshAccountEmails(SwitcherConfig config, string defaultSystemDataDir)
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

            bool quotaSwapActive = QuotaService.IsQuotaSwapInProgress ||
                                   QuotaService.HasPendingJournal(this) ||
                                   Program.HasPendingSwitchJournal(this);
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
                string email = ReadLastLoginUsernameFromDir(dataDir, out storageWriteUtc);
                if (string.IsNullOrWhiteSpace(email)) continue;

                // 4. Ignore default app_storage.json writes made by QuotaSwap or stale from before switching back.
                if (p.IsDefaultSystemProfile)
                {
                    if (quotaSwapTouchedUtc != DateTime.MinValue && storageWriteUtc <= quotaSwapTouchedUtc)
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

            try
            {
                if (!File.Exists(appStoragePath)) return "";
                const int maxStorageBytes = 4 * 1024 * 1024;
                DateTime beforeUtc = File.GetLastWriteTimeUtc(appStoragePath);
                string json;
                using (var fs = new FileStream(appStoragePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= 0 || fs.Length > maxStorageBytes) return "";
                    using (var ms = new MemoryStream((int)Math.Min(fs.Length, 65536)))
                    {
                        byte[] buf = new byte[8192];
                        int total = 0;
                        int read;
                        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += read;
                            if (total > maxStorageBytes) return "";
                            ms.Write(buf, 0, read);
                        }
                        if (total == 0) return "";
                        using (var sr = new StreamReader(new MemoryStream(ms.GetBuffer(), 0, (int)ms.Length, false), Encoding.UTF8, true))
                        {
                            json = sr.ReadToEnd();
                        }
                    }
                }
                DateTime afterUtc = File.GetLastWriteTimeUtc(appStoragePath);
                if (beforeUtc != afterUtc) return "";
                writeTimeUtc = afterUtc;

                if (string.IsNullOrWhiteSpace(json)) return "";
                var serializer = new JavaScriptSerializer { MaxJsonLength = maxStorageBytes };
                var dict = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return "";

                object val;
                if (dict.TryGetValue("agy.onboarding.lastLoginUsername", out val) && val is string)
                {
                    string username = ((string)val).Trim();
                    // Only accept plausible non-empty account labels (no whitespace/control characters)
                    if (username.Length > 0 && username.Length <= 128 && !ContainsWhitespaceOrControl(username))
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

        private static bool ContainsWhitespaceOrControl(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (char.IsWhiteSpace(ch) || char.IsControl(ch)) return true;
            }
            return false;
        }

        private SwitcherConfig TryDeserializeConfig(byte[] bytes, out LoadStatus status)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 8L * 1024L * 1024L)
            {
                status = LoadStatus.Corrupt;
                return null;
            }
            try
            {
                string json;
                using (var ms = new MemoryStream(bytes, false))
                using (var sr = new StreamReader(ms, Encoding.UTF8, true))
                {
                    json = sr.ReadToEnd();
                }
                if (string.IsNullOrWhiteSpace(json))
                {
                    status = LoadStatus.Corrupt;
                    return null;
                }
                var dict = _serializer.DeserializeObject(json) as Dictionary<string, object>;
                object profilesObj;
                if (dict == null || !dict.TryGetValue("Profiles", out profilesObj) || !(profilesObj is object[]))
                {
                    status = LoadStatus.Corrupt;
                    return null;
                }
                SwitcherConfig cfg = _serializer.Deserialize<SwitcherConfig>(json);
                status = cfg != null ? LoadStatus.Ok : LoadStatus.Corrupt;
                return cfg;
            }
            catch
            {
                status = LoadStatus.Corrupt;
                return null;
            }
        }

        private byte[] ReadCappedBytesWithRetry(string path, out LoadStatus status)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (fs.Length > 8L * 1024L * 1024L)
                        {
                            status = LoadStatus.Corrupt;
                            return null;
                        }
                        int len = (int)fs.Length;
                        byte[] buf = new byte[len];
                        int offset = 0;
                        while (offset < len)
                        {
                            int read = fs.Read(buf, offset, len - offset);
                            if (read <= 0) break;
                            offset += read;
                        }
                        if (offset != len)
                        {
                            if (attempt < 2) { System.Threading.Thread.Sleep(50 * (attempt + 1)); continue; }
                            status = LoadStatus.IoError;
                            return null;
                        }
                        status = LoadStatus.Ok;
                        return buf;
                    }
                }
                catch (FileNotFoundException)
                {
                    status = LoadStatus.Missing;
                    return null;
                }
                catch (DirectoryNotFoundException)
                {
                    status = LoadStatus.Missing;
                    return null;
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
            }
            status = LoadStatus.IoError;
            return null;
        }

        private SwitcherConfig TryLoadFile(string path, out LoadStatus status)
        {
            byte[] bytes = ReadCappedBytesWithRetry(path, out status);
            if (status != LoadStatus.Ok) return null;
            return TryDeserializeConfig(bytes, out status);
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

                string compactJson = _serializer.Serialize(config);
                string json = PrettyPrintJson(compactJson);
                if (Encoding.UTF8.GetByteCount(json) > 8 * 1024 * 1024)
                {
                    json = compactJson;
                }
                if (Encoding.UTF8.GetByteCount(json) > 8 * 1024 * 1024)
                {
                    throw new InvalidDataException("Serialized profiles.json exceeds 8 MB safety limit.");
                }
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

                    // Retry briefly in case another process (e.g. plugin) or AV briefly holds the file open
                    int attempts = 0;
                    while (true)
                    {
                        try
                        {
                            if (!movedMain && File.Exists(_configPath))
                            {
                                bool replaceBackup = false;
                                if (updateBackup)
                                {
                                    LoadStatus diskStatus;
                                    SwitcherConfig existing = TryLoadFile(_configPath, out diskStatus);
                                    if (diskStatus == LoadStatus.IoError)
                                    {
                                        throw new IOException("Existing profiles.json is temporarily locked; retrying backup check.");
                                    }
                                    replaceBackup = (diskStatus == LoadStatus.Ok && existing != null);
                                }
                                File.Replace(tempPath, _configPath, replaceBackup ? _backupPath : null, true);
                                movedMain = true;
                            }
                            else if (!movedMain)
                            {
                                File.Move(tempPath, _configPath);
                                movedMain = true;
                            }
                            if (updateBackup && movedMain && !File.Exists(_backupPath))
                            {
                                WriteBackupFileAtomic(json, _backupPath);
                            }
                            break;
                        }
                        catch (IOException)
                        {
                            attempts++;
                            if (attempts >= 5) throw;
                            System.Threading.Thread.Sleep(60 * attempts);
                        }
                        catch (UnauthorizedAccessException)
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

        private static void WriteBackupFileAtomic(string json, string backupPath)
        {
            string bakTmp = backupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(bakTmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.Write(json);
                    sw.Flush();
                    fs.Flush(true);
                }
                if (File.Exists(backupPath)) File.Replace(bakTmp, backupPath, null, true);
                else File.Move(bakTmp, backupPath);
            }
            catch
            {
                TryDeleteFile(bakTmp);
            }
        }

        public bool RollbackFromBackup()
        {
            return RollbackFromBackup(null);
        }

        internal bool RollbackFromBackup(string expectedActiveProfileId)
        {
            lock (_syncRoot)
            {
                LoadStatus readStatus;
                byte[] bytes = ReadCappedBytesWithRetry(_backupPath, out readStatus);
                if (readStatus != LoadStatus.Ok || bytes == null) return false;
                LoadStatus bakStatus;
                SwitcherConfig backup = TryDeserializeConfig(bytes, out bakStatus);
                if (bakStatus != LoadStatus.Ok || backup == null) return false;
                if (!string.IsNullOrEmpty(expectedActiveProfileId) &&
                    !string.Equals(backup.ActiveProfileId, expectedActiveProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                string tempPath = _configPath + ".rollback." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                    int attempts = 0;
                    while (true)
                    {
                        try
                        {
                            if (File.Exists(_configPath))
                            {
                                File.Replace(tempPath, _configPath, null, true);
                            }
                            else
                            {
                                File.Move(tempPath, _configPath);
                            }
                            break;
                        }
                        catch (IOException)
                        {
                            attempts++;
                            if (attempts >= 5) throw;
                            System.Threading.Thread.Sleep(50 * attempts);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            attempts++;
                            if (attempts >= 5) throw;
                            System.Threading.Thread.Sleep(50 * attempts);
                        }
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

        private bool ProfileSlotOccupied(SwitcherConfig config, string id)
        {
            if (FindById(config, id) != null) return true;
            string candidate = Path.Combine(_profilesDir, SanitizeProfileId(id));
            try
            {
                File.GetAttributes(candidate);
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private ProfileItem AddBlankProfileCore(SwitcherConfig config, bool save)
        {
            lock (_syncRoot)
            {
                EnsureDirectories();
                int nextNum = config.Profiles.Count + 1;
                string uniqueId = "account-" + nextNum;
                int attempts = 0;
                while (ProfileSlotOccupied(config, uniqueId))
                {
                    if (++attempts > 10000)
                        throw new IOException("Could not allocate a unique profile directory ID.");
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
                EnsureDirectories();
                string baseId = GenerateProfileId(name);
                string uniqueId = baseId;
                int counter = 2;
                int attempts = 0;
                while (ProfileSlotOccupied(config, uniqueId))
                {
                    if (++attempts > 10000)
                        throw new IOException("Could not allocate a unique profile directory ID.");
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

                if (deleteFolder && !save)
                    throw new InvalidOperationException("Refusing to delete profile directory before config is saved.");

                string dir = GetProfileDataDir(item);
                config.Profiles.Remove(item);
                if (save) SaveAtomic(config);

                if (deleteFolder && Directory.Exists(dir))
                {
                    // Safety check: only delete directories strictly inside _profilesDir, never following reparse points
                    string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
                    string fullRoot = Path.GetFullPath(_profilesDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (fullDir.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) &&
                        !ContainsReparsePointInAncestors(fullDir) &&
                        !ContainsReparsePoint(fullDir))
                    {
                        Directory.Delete(fullDir, true);
                    }
                }
            }
        }

        internal static bool ContainsReparsePointInAncestors(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return true;
                string cur = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string root = (Path.GetPathRoot(cur) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                while (!string.IsNullOrEmpty(cur) && !string.Equals(cur, root, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0) return true;
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                    string parent = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                    cur = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        internal static bool ContainsReparsePoint(string path)
        {
            try
            {
                FileAttributes attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                if ((attrs & FileAttributes.Directory) == 0) return false;

                // Iterative TopDirectoryOnly walk so we NEVER traverse into a junction/symlink
                var stack = new Stack<string>();
                stack.Push(path);
                while (stack.Count > 0)
                {
                    string cur = stack.Pop();
                    foreach (string file in Directory.GetFiles(cur, "*", SearchOption.TopDirectoryOnly))
                    {
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return true;
                    }
                    foreach (string sub in Directory.GetDirectories(cur, "*", SearchOption.TopDirectoryOnly))
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) return true;
                        stack.Push(sub);
                    }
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
            if (clean.Length > 64) clean = clean.Substring(0, 64).Trim('-');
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
                if (candidate.Length > 64) candidate = candidate.Substring(0, 64).Trim('-');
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
                    string candidateWithSuffix;
                    do
                    {
                        string suffixText = "-" + suffix;
                        int maxBaseLen = Math.Max(0, 64 - suffixText.Length);
                        string trimmedBase = baseId.Length > maxBaseLen ? baseId.Substring(0, maxBaseLen).Trim('-') : baseId;
                        if (string.IsNullOrEmpty(trimmedBase))
                        {
                            trimmedBase = "p-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                        }
                        candidateWithSuffix = trimmedBase + suffixText;
                        suffix++;
                    } while (seenIds.Contains(candidateWithSuffix));
                    p.Id = candidateWithSuffix;
                }
                seenIds.Add(p.Id);

                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Id;
                if (!IsValidHexColor(p.ColorHex)) p.ColorHex = "#2563EB";
                if (p.IsDefaultSystemProfile)
                {
                    if (hasDefault) p.IsDefaultSystemProfile = false;
                    else hasDefault = true;
                }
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
