using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace AntigravitySwitcher
{
    internal static class Launcher
    {
        public static string FindAntigravityExe(string preferredPath)
        {
            if (!string.IsNullOrWhiteSpace(preferredPath))
            {
                try
                {
                    if (Path.IsPathRooted(preferredPath) &&
                        string.Equals(Path.GetExtension(preferredPath), ".exe", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(preferredPath))
                    {
                        return Path.GetFullPath(preferredPath);
                    }
                }
                catch
                {
                }
            }

            var candidates = new List<string>();
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            if (!string.IsNullOrEmpty(localAppData))
            {
                candidates.Add(Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"));
                candidates.Add(Path.Combine(localAppData, "Antigravity", "Antigravity.exe"));
            }
            if (!string.IsNullOrEmpty(programFiles))
            {
                candidates.Add(Path.Combine(programFiles, "Antigravity", "Antigravity.exe"));
            }
            if (!string.IsNullOrEmpty(programFilesX86))
            {
                candidates.Add(Path.Combine(programFilesX86, "Antigravity", "Antigravity.exe"));
            }

            foreach (string path in candidates)
            {
                try
                {
                    if (File.Exists(path)) return Path.GetFullPath(path);
                }
                catch
                {
                }
            }

            return null;
        }

        public static void LaunchProfile(string antigravityExe, ProfileStore store, ProfileItem profile)
        {
            if (string.IsNullOrWhiteSpace(antigravityExe) || !File.Exists(antigravityExe))
            {
                throw new FileNotFoundException(I18n.T("فایل اجرایی Antigravity.exe پیدا نشد. لطفاً مسیر آن را در تنظیمات انتخاب کنید.", "Antigravity.exe was not found. Please select it from App Path."));
            }
            if (profile == null) throw new ArgumentNullException("profile");

            string dataDir = store.GetProfileDataDir(profile);
            if (!profile.IsDefaultSystemProfile)
            {
                Directory.CreateDirectory(dataDir);
            }

            string args = profile.IsDefaultSystemProfile
                ? ""
                : "--user-data-dir=\"" + dataDir + "\"";

            var psi = new ProcessStartInfo
            {
                FileName = antigravityExe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(antigravityExe),
                UseShellExecute = true
            };

            using (Process launched = Process.Start(psi))
            {
            }
        }
    }
}
