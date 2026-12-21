using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace AntigravitySwitcher
{
    internal sealed class RunningStatus
    {
        public int AntigravityCount { get; set; }
        public int LanguageServerCount { get; set; }
        public List<int> AntigravityPids { get; set; }
        public List<int> LanguageServerPids { get; set; }

        public bool IsRunning
        {
            get { return AntigravityCount > 0 || LanguageServerCount > 0; }
        }

        public RunningStatus()
        {
            AntigravityPids = new List<int>();
            LanguageServerPids = new List<int>();
        }
    }

    internal sealed class FileLockHandle : IDisposable
    {
        private FileStream _stream;

        public FileLockHandle(FileStream stream)
        {
            _stream = stream;
        }

        public void Dispose()
        {
            if (_stream != null)
            {
                try { _stream.Dispose(); } catch { }
                _stream = null;
            }
        }
    }

    internal static class ProcessGuard
    {
        public static FileLockHandle AcquireLock(string lockPath, int timeoutMs)
        {
            string dir = Path.GetDirectoryName(lockPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    var fs = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    try
                    {
                        byte[] info = System.Text.Encoding.UTF8.GetBytes("pid=" + Process.GetCurrentProcess().Id + "\n");
                        fs.SetLength(0);
                        fs.Write(info, 0, info.Length);
                        fs.Flush();
                    }
                    catch
                    {
                    }
                    return new FileLockHandle(fs);
                }
                catch (IOException)
                {
                    if (sw.ElapsedMilliseconds >= timeoutMs)
                    {
                        return null;
                    }
                    Thread.Sleep(150);
                }
            }
        }

        public static RunningStatus CheckRunning(string knownAntigravityExePath)
        {
            var status = new RunningStatus();
            HashSet<int> tempLsPids = LanguageServerQuota.LoadTempPids(ProfileStore.GetDefaultRootDir());
            string expectedInstallDir = "";
            if (!string.IsNullOrWhiteSpace(knownAntigravityExePath))
            {
                try
                {
                    expectedInstallDir = Path.GetDirectoryName(Path.GetFullPath(knownAntigravityExePath)) ?? "";
                }
                catch
                {
                    expectedInstallDir = "";
                }
            }

            Process[] all;
            try
            {
                all = Process.GetProcesses();
            }
            catch
            {
                return status;
            }

            foreach (Process p in all)
            {
                try
                {
                    string name = p.ProcessName ?? "";
                    if (string.Equals(name, "Antigravity", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = TryGetProcessPath(p);
                        bool matchesInstall = true;
                        if (!string.IsNullOrEmpty(expectedInstallDir) && !string.IsNullOrEmpty(path))
                        {
                            matchesInstall = IsInsideDirectory(path, expectedInstallDir);
                        }
                        if (matchesInstall)
                        {
                            status.AntigravityPids.Add(p.Id);
                            status.AntigravityCount++;
                        }
                    }
                    else if (string.Equals(name, "language_server", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = TryGetProcessPath(p);
                        bool belongsToAntigravity = false;
                        if (!string.IsNullOrEmpty(path))
                        {
                            if (!string.IsNullOrEmpty(expectedInstallDir) &&
                                IsInsideDirectory(path, expectedInstallDir))
                            {
                                belongsToAntigravity = true;
                            }
                            else if (path.IndexOf("\\antigravity\\resources\\", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                belongsToAntigravity = true;
                            }
                        }
                        if (belongsToAntigravity)
                        {
                            // Temporary quota language_server processes belong to the fallback quota
                            // method, not to a real Antigravity instance; never count or close them.
                            if (tempLsPids.Contains(p.Id)) continue;
                            status.LanguageServerPids.Add(p.Id);
                            status.LanguageServerCount++;
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            return status;
        }

        public static bool CloseAntigravityGracefully(string knownAntigravityExePath, int waitMs, bool allowForceKill, out string errorMessage)
        {
            errorMessage = null;
            RunningStatus initial = CheckRunning(knownAntigravityExePath);
            if (!initial.IsRunning) return true;

            // Step 1: Request graceful close on main windows
            foreach (int pid in initial.AntigravityPids)
            {
                try
                {
                    using (Process p = Process.GetProcessById(pid))
                    {
                        if (p.MainWindowHandle != IntPtr.Zero)
                        {
                            p.CloseMainWindow();
                        }
                    }
                }
                catch
                {
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs)
            {
                if (!CheckRunning(knownAntigravityExePath).IsRunning)
                {
                    return true;
                }
                Thread.Sleep(250);
            }

            if (!allowForceKill)
            {
                errorMessage = I18n.T(
                    "برنامهٔ Antigravity هنوز در حال اجرا است. لطفاً آن را به‌صورت کامل ببندید و دوباره تلاش کنید.",
                    "Antigravity is still running. Please close it completely and try again."
                );
                return false;
            }

            // Step 2: Force stop remaining Antigravity & its language_server processes
            RunningStatus remaining = CheckRunning(knownAntigravityExePath);
            foreach (int pid in remaining.AntigravityPids)
            {
                TryKill(pid);
            }
            foreach (int pid in remaining.LanguageServerPids)
            {
                TryKill(pid);
            }

            sw.Restart();
            while (sw.ElapsedMilliseconds < 4000)
            {
                if (!CheckRunning(knownAntigravityExePath).IsRunning)
                {
                    return true;
                }
                Thread.Sleep(200);
            }

            errorMessage = I18n.T(
                "بعضی از پردازه‌های Antigravity بسته نشدند. لطفاً از Task Manager بررسی کنید.",
                "Some Antigravity processes did not exit. Please check Task Manager."
            );
            return false;
        }

        private static void TryKill(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    p.Kill();
                    p.WaitForExit(2000);
                }
            }
            catch
            {
            }
        }

        public static bool IsInsideDirectory(string filePath, string dirPath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(dirPath)) return false;
            try
            {
                string fullFile = Path.GetFullPath(filePath);
                string fullDir = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return fullFile.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static string TryGetProcessPath(Process p)
        {
            try
            {
                return p.MainModule != null ? p.MainModule.FileName : "";
            }
            catch
            {
                return "";
            }
        }
    }
}
