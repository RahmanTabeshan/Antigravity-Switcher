using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AntigravitySwitcher
{
    internal sealed class TrackedProcess
    {
        public int Pid { get; set; }
        public long StartTicksUtc { get; set; }
        public string ProcessName { get; set; }
    }

    internal sealed class RunningStatus
    {
        public int AntigravityCount { get; set; }
        public int LanguageServerCount { get; set; }
        public List<int> AntigravityPids { get; set; }
        public List<int> LanguageServerPids { get; set; }
        public List<TrackedProcess> AntigravityProcesses { get; set; }
        public List<TrackedProcess> LanguageServerProcesses { get; set; }

        public bool IsRunning
        {
            get { return AntigravityCount > 0 || LanguageServerCount > 0; }
        }

        public RunningStatus()
        {
            AntigravityPids = new List<int>();
            LanguageServerPids = new List<int>();
            AntigravityProcesses = new List<TrackedProcess>();
            LanguageServerProcesses = new List<TrackedProcess>();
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
        private static readonly int CurrentPid = GetCurrentPidSafe();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathNameW(string lpszShortPath, [Out] StringBuilder lpszLongPath, uint cchBuffer);

        private static int GetCurrentPidSafe()
        {
            using (Process self = Process.GetCurrentProcess())
            {
                return self.Id;
            }
        }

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
                        byte[] info = Encoding.UTF8.GetBytes("pid=" + CurrentPid + "\n");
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
                catch (UnauthorizedAccessException)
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

            var unreadableLanguageServers = new List<TrackedProcess>();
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
                            status.AntigravityProcesses.Add(new TrackedProcess
                            {
                                Pid = p.Id,
                                StartTicksUtc = TryGetStartTicksUtc(p),
                                ProcessName = name
                            });
                            status.AntigravityCount++;
                        }
                    }
                    else if (string.Equals(name, "language_server", StringComparison.OrdinalIgnoreCase))
                    {
                        if (tempLsPids.Contains(p.Id)) continue;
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
                        else
                        {
                            unreadableLanguageServers.Add(new TrackedProcess
                            {
                                Pid = p.Id,
                                StartTicksUtc = TryGetStartTicksUtc(p),
                                ProcessName = name
                            });
                        }
                        if (belongsToAntigravity)
                        {
                            status.LanguageServerPids.Add(p.Id);
                            status.LanguageServerProcesses.Add(new TrackedProcess
                            {
                                Pid = p.Id,
                                StartTicksUtc = TryGetStartTicksUtc(p),
                                ProcessName = name
                            });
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

            // Fail closed if Antigravity is running and a non-temp language_server's module path was unreadable
            if (status.AntigravityCount > 0 && unreadableLanguageServers.Count > 0)
            {
                foreach (TrackedProcess tp in unreadableLanguageServers)
                {
                    status.LanguageServerPids.Add(tp.Pid);
                    status.LanguageServerProcesses.Add(tp);
                    status.LanguageServerCount++;
                }
            }

            return status;
        }

        private static long TryGetStartTicksUtc(Process p)
        {
            try { return p.StartTime.ToUniversalTime().Ticks; }
            catch { return 0; }
        }

        private static bool MatchesTrackedProcess(Process p, TrackedProcess expected)
        {
            if (p == null || expected == null) return false;
            try
            {
                if (!string.Equals(p.ProcessName, expected.ProcessName, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (expected.StartTicksUtc > 0)
                {
                    long actual = TryGetStartTicksUtc(p);
                    if (actual <= 0 || Math.Abs(actual - expected.StartTicksUtc) > TimeSpan.TicksPerSecond * 2)
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool CloseAntigravityGracefully(string knownAntigravityExePath, int waitMs, bool allowForceKill, out string errorMessage)
        {
            errorMessage = null;
            RunningStatus initial = CheckRunning(knownAntigravityExePath);
            if (!initial.IsRunning) return true;

            // Step 1: Request graceful close on main windows (verify PID identity against reuse)
            int signaled = 0;
            foreach (TrackedProcess tp in initial.AntigravityProcesses)
            {
                try
                {
                    using (Process p = Process.GetProcessById(tp.Pid))
                    {
                        if (!MatchesTrackedProcess(p, tp)) continue;
                        if (p.MainWindowHandle != IntPtr.Zero)
                        {
                            if (p.CloseMainWindow()) signaled++;
                        }
                    }
                }
                catch
                {
                }
            }

            if (signaled > 0 || !allowForceKill)
            {
                int effectiveWait = signaled > 0 ? waitMs : Math.Min(waitMs, 1500);
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < effectiveWait)
                {
                    if (!CheckRunning(knownAntigravityExePath).IsRunning)
                    {
                        return true;
                    }
                    Thread.Sleep(250);
                }
            }

            if (!allowForceKill)
            {
                errorMessage = I18n.T(
                    "برنامهٔ Antigravity هنوز در حال اجرا است. لطفاً آن را به‌صورت کامل ببندید و دوباره تلاش کنید.",
                    "Antigravity is still running. Please close it completely and try again."
                );
                return false;
            }

            // Step 2: Signal Kill on remaining verified Antigravity & language_server processes, then wait in parallel
            RunningStatus remaining = CheckRunning(knownAntigravityExePath);
            foreach (TrackedProcess tp in remaining.AntigravityProcesses)
            {
                TryKill(tp);
            }
            foreach (TrackedProcess tp in remaining.LanguageServerProcesses)
            {
                TryKill(tp);
            }

            Stopwatch killSw = Stopwatch.StartNew();
            while (killSw.ElapsedMilliseconds < 4000)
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

        private static void TryKill(TrackedProcess tp)
        {
            if (tp == null) return;
            try
            {
                using (Process p = Process.GetProcessById(tp.Pid))
                {
                    if (!MatchesTrackedProcess(p, tp)) return;
                    p.Kill();
                }
            }
            catch
            {
            }
        }

        private static string TryGetLongFullPath(string path)
        {
            string full = Path.GetFullPath(path);
            try
            {
                uint needed = GetLongPathNameW(full, null, 0);
                if (needed > 0 && needed <= 32768)
                {
                    var sb = new StringBuilder((int)needed + 1);
                    uint written = GetLongPathNameW(full, sb, (uint)sb.Capacity);
                    if (written > 0 && written < sb.Capacity)
                    {
                        return sb.ToString();
                    }
                }
            }
            catch
            {
            }
            return full;
        }

        public static bool IsInsideDirectory(string filePath, string dirPath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(dirPath)) return false;
            try
            {
                string fullFile = TryGetLongFullPath(filePath);
                string fullDir = TryGetLongFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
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
