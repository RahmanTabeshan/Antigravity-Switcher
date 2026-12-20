using System;
using System.Collections.Generic;

namespace AntigravitySwitcher
{
    internal sealed class QuotaBucket
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Window { get; set; }
        public double RemainingFraction { get; set; }
        public string ResetTime { get; set; }

        public QuotaBucket()
        {
            Id = "";
            Name = "";
            Window = "";
            RemainingFraction = -1;
            ResetTime = "";
        }
    }

    internal sealed class QuotaGroup
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<QuotaBucket> Buckets { get; set; }

        public QuotaGroup()
        {
            Name = "";
            Description = "";
            Buckets = new List<QuotaBucket>();
        }
    }

    internal sealed class QuotaSnapshot
    {
        public string UpdatedAt { get; set; }
        public List<QuotaGroup> Groups { get; set; }
        public List<string> AvailableModels { get; set; }

        public QuotaSnapshot()
        {
            UpdatedAt = "";
            Groups = new List<QuotaGroup>();
            AvailableModels = new List<string>();
        }
    }

    internal sealed class ProfileItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string AccountEmail { get; set; }
        public string Description { get; set; }
        public string ColorHex { get; set; }
        public bool IsDefaultSystemProfile { get; set; }
        public string CreatedAt { get; set; }
        public string LastUsedAt { get; set; }
        public QuotaSnapshot Quota { get; set; }

        public ProfileItem()
        {
            Id = "";
            Name = "";
            AccountEmail = "";
            Description = "";
            ColorHex = "#2563EB";
            IsDefaultSystemProfile = false;
            CreatedAt = DateTime.UtcNow.ToString("o");
            LastUsedAt = "";
            Quota = null;
        }

        [System.Web.Script.Serialization.ScriptIgnore]
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(AccountEmail))
                {
                    return AccountEmail.Trim();
                }
                return string.IsNullOrWhiteSpace(Name) ? Id : Name.Trim();
            }
        }
    }

    internal sealed class SwitcherConfig
    {
        public int SchemaVersion { get; set; }
        public string ActiveProfileId { get; set; }
        public string AntigravityExePath { get; set; }
        public bool MinimizeToTray { get; set; }
        public bool CloseToTray { get; set; }
        public bool PrivacyMode { get; set; }
        public bool AutoCheckUpdates { get; set; }
        public string ThemeMode { get; set; } // "dark", "light", "system"
        public string Language { get; set; }  // "fa", "en"
        public List<ProfileItem> Profiles { get; set; }

        public SwitcherConfig()
        {
            SchemaVersion = 1;
            ActiveProfileId = "default";
            AntigravityExePath = "";
            MinimizeToTray = true;
            CloseToTray = true;
            PrivacyMode = false;
            AutoCheckUpdates = true;
            ThemeMode = "dark";
            Language = "en";
            Profiles = new List<ProfileItem>();
        }
    }
}
