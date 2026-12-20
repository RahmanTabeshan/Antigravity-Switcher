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

        public SwitcherConfig Load(out string warningMessage)
        {
            warningMessage = null;
            EnsureDirectories();

            if (!File.Exists(_configPath))
            {
                if (File.Exists(_backupPath))
                {
                    SwitcherConfig recovered = TryLoadFile(_backupPath);
                    if (recovered != null)
                    {
                        warningMessage = "فایل تنظیمات اصلی پیدا نشد و از نسخهٔ پشتیبان بازیابی شد.";
                        SaveAtomic(recovered);
                        return Normalize(recovered);
                    }
                }
                SwitcherConfig fresh = CreateDefaultConfig();
                SaveAtomic(fresh);
                return fresh;
            }

            SwitcherConfig config = TryLoadFile(_configPath);
            if (config == null)
            {
                SwitcherConfig recovered = TryLoadFile(_backupPath);
                if (recovered != null)
                {
                    warningMessage = "فایل تنظیمات آسیب دیده بود و از آخرین نسخهٔ پشتیبان بازیابی شد.";
                    SaveAtomic(recovered);
                    return Normalize(recovered);
                }

                string corruptCopy = _configPath + ".corrupt." + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { File.Copy(_configPath, corruptCopy, true); } catch { }
                warningMessage = "فایل تنظیمات قابل خواندن نبود و یک تنظیمات پیش‌فرض جدید ساخته شد.";
                SwitcherConfig fresh = CreateDefaultConfig();
                SaveAtomic(fresh);
                return fresh;
            }

            return Normalize(config);
        }

        /// <summary>
        /// Reads ONLY the non-secret "agy.onboarding.lastLoginUsername" key from each profile's
        /// app_storage.json so the UI can show Antigravity's own Gmail display name automatically.
        /// Never reads any token, cookie, or auth field.
        /// </summary>
        public bool RefreshAccountEmails(SwitcherConfig config)
        {
            if (config == null || config.Profiles == null) return false;
            bool changed = false;

            foreach (ProfileItem p in config.Profiles)
            {
                if (p == null) continue;
                string email = ReadLastLoginUsername(GetProfileDataDir(p));
                if (!string.IsNullOrWhiteSpace(email) && !string.Equals(p.AccountEmail, email, StringComparison.Ordinal))
                {
                    p.AccountEmail = email;
                    changed = true;
                }
            }

            if (changed)
            {
                try { SaveAtomic(config); } catch { }
            }
            return changed;
        }

        private string ReadLastLoginUsername(string profileDataDir)
        {
            if (string.IsNullOrWhiteSpace(profileDataDir)) return "";
            string appStoragePath = Path.Combine(profileDataDir, "app_storage.json");
            if (!File.Exists(appStoragePath)) return "";

            try
            {
                string json = File.ReadAllText(appStoragePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return "";
                var dict = _serializer.DeserializeObject(json) as Dictionary<string, object>;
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
            if (!File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;
                SwitcherConfig cfg = _serializer.Deserialize<SwitcherConfig>(json);
                return cfg;
            }
            catch
            {
                return null;
            }
        }

        public void SaveAtomic(SwitcherConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            EnsureDirectories();
            config = Normalize(config);

            string json = PrettyPrintJson(_serializer.Serialize(config));
            string tempPath = _configPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.Write(json);
                    sw.Flush();
                    fs.Flush(true);
                }

                if (File.Exists(_configPath))
                {
                    // Atomic replace with backup on Windows NTFS
                    File.Replace(tempPath, _configPath, _backupPath, true);
                }
                else
                {
                    File.Move(tempPath, _configPath);
                    File.Copy(_configPath, _backupPath, true);
                }
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        public bool RollbackFromBackup()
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

        private static readonly string[] AutoColors = new string[]
        {
            "#2563EB", "#16A34A", "#7C3AED", "#EA580C", "#0891B2", "#DC2626", "#475569"
        };

        public ProfileItem AddBlankProfile(SwitcherConfig config)
        {
            int nextNum = config.Profiles.Count + 1;
            string uniqueId = "account-" + nextNum;
            while (FindById(config, uniqueId) != null)
            {
                nextNum++;
                uniqueId = "account-" + nextNum;
            }

            string color = AutoColors[(config.Profiles.Count) % AutoColors.Length];
            var item = new ProfileItem
            {
                Id = uniqueId,
                Name = "اکانت جدید #" + nextNum,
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
            SaveAtomic(config);
            return item;
        }

        public ProfileItem AddProfile(SwitcherConfig config, string name, string description, string colorHex)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("نام اکانت نمی‌تواند خالی باشد.");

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

        public void UpdateProfile(SwitcherConfig config, string id, string name, string description, string colorHex)
        {
            ProfileItem item = FindById(config, id);
            if (item == null) throw new InvalidOperationException("پروفایل پیدا نشد.");
            if (!string.IsNullOrWhiteSpace(name))
            {
                item.Name = name.Trim();
            }
            item.Description = (description ?? "").Trim();
            if (IsValidHexColor(colorHex)) item.ColorHex = colorHex.Trim();
            SaveAtomic(config);
        }

        public void RemoveProfileFromList(SwitcherConfig config, string id, bool deleteFolder)
        {
            ProfileItem item = FindById(config, id);
            if (item == null) throw new InvalidOperationException("پروفایل پیدا نشد.");
            if (item.IsDefaultSystemProfile)
                throw new InvalidOperationException("پروفایل پیش‌فرض سیستم را نمی‌توان حذف کرد.");

            string dir = GetProfileDataDir(item);
            config.Profiles.Remove(item);
            if (string.Equals(config.ActiveProfileId, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                config.ActiveProfileId = config.Profiles.Count > 0 ? config.Profiles[0].Id : "default";
            }
            SaveAtomic(config);

            if (deleteFolder && Directory.Exists(dir))
            {
                // Safety check: only delete directories strictly inside _profilesDir
                string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
                string fullRoot = Path.GetFullPath(_profilesDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (fullDir.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(fullDir, true);
                }
            }
        }

        public ProfileItem FindById(SwitcherConfig config, string id)
        {
            if (config == null || config.Profiles == null || string.IsNullOrWhiteSpace(id)) return null;
            foreach (ProfileItem p in config.Profiles)
            {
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
            return slug;
        }

        public static string SanitizeProfileId(string id)
        {
            string clean = Regex.Replace((id ?? "").Trim().ToLowerInvariant(), @"[^a-z0-9\-_]", "");
            if (string.IsNullOrEmpty(clean)) throw new ArgumentException("شناسهٔ پروفایل نامعتبر است.");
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
                        Name = "اکانت فعلی (پیش‌فرض)",
                        Description = "پروفایل اصلی Antigravity در AppData\\Roaming\\Antigravity",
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
            bool hasDefault = false;
            foreach (ProfileItem p in cfg.Profiles)
            {
                if (p == null) continue;
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = "profile-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = p.Id;
                if (!IsValidHexColor(p.ColorHex)) p.ColorHex = "#2563EB";
                if (p.IsDefaultSystemProfile) hasDefault = true;
            }
            if (!hasDefault)
            {
                cfg.Profiles.Insert(0, CreateDefaultConfig().Profiles[0]);
            }
            if (string.IsNullOrWhiteSpace(cfg.ActiveProfileId))
            {
                cfg.ActiveProfileId = cfg.Profiles[0].Id;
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

        private static string PrettyPrintJson(string json)
        {
            var sb = new StringBuilder();
            bool inString = false;
            bool escaped = false;
            int indent = 0;

            foreach (char ch in json)
            {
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
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(' ', indent * 2);
                        break;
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
