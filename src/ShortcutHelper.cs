using System;
using System.IO;
using System.Reflection;

namespace AntigravitySwitcher
{
    internal static class ShortcutHelper
    {
        public static string CreateProfileShortcut(
            ProfileItem profile,
            string switcherExePath,
            string antigravityExePath,
            bool onStartMenu)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (string.IsNullOrWhiteSpace(switcherExePath) || !File.Exists(switcherExePath))
                throw new FileNotFoundException("فایل اجرایی Antigravity Switcher.exe پیدا نشد.");

            string targetDir = onStartMenu
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Antigravity Switcher")
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            Directory.CreateDirectory(targetDir);

            string safeName = SanitizeFileName("Antigravity - " + profile.Name);
            string linkPath = Path.Combine(targetDir, safeName + ".lnk");

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
                throw new InvalidOperationException("سرویس WScript.Shell برای ساخت شورتکات در دسترس نیست.");

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { linkPath }
            );

            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { switcherExePath });
            scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--switch \"" + profile.Id + "\"" });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(switcherExePath) });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "اجرای امن Antigravity با پروفایل " + profile.Name });

            // Use Antigravity Switcher's own distinct icon for shortcuts
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { switcherExePath + ",0" });

            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return linkPath;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '-');
            }
            return name.Trim();
        }
    }
}
