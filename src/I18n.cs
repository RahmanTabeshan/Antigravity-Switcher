using System;

namespace AntigravitySwitcher
{
    internal static class I18n
    {
        private static volatile string _currentLanguage = "en";

        public static string CurrentLanguage
        {
            get { return _currentLanguage; }
            set { _currentLanguage = Normalize(value); }
        }

        public static bool IsEnglish
        {
            get { return string.Equals(CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsRtl
        {
            get { return !IsEnglish; }
        }

        public static string Normalize(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return "en";
            return lang.Trim().ToLowerInvariant() == "fa" ? "fa" : "en";
        }

        public static void SetLanguage(string lang)
        {
            CurrentLanguage = Normalize(lang);
        }

        public static string T(string fa, string en)
        {
            return IsEnglish ? en : fa;
        }

        public static string ModelsCount(int count)
        {
            return IsEnglish ? (count == 1 ? "1 model" : count + " models") : (count + " مدل");
        }

        public static string ProfilesCount(int count)
        {
            return IsEnglish ? (count == 1 ? "1 profile" : count + " profiles") : (count + " پروفایل");
        }

        public static string ConnectedCount(int count)
        {
            return IsEnglish ? (count + " connected") : (count + " اکانت متصل به جیمیل");
        }

        public static string ThemeModeLabel(string mode)
        {
            switch (Theme.NormalizeMode(mode))
            {
                case "light": return T("روشن", "Light");
                case "system": return T("سیستم", "System");
                default: return T("تاریک", "Dark");
            }
        }

        public static string LanguageLabel(string lang)
        {
            return Normalize(lang) == "en" ? "English" : "فارسی";
        }
    }
}
