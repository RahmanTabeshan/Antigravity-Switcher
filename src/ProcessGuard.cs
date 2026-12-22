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
        public bool EnumerationFailed { get; set; }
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

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint PROCESS_TERMINATE = 0x0001;
        private const uint FILE_NAME_NORMALIZED = 0x0;
        private const uint VOLUME_NAME_DOS = 0x0;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_SHARE_READ_WRITE_DELETE = 0x07;
        private const uint OPEN_EXISTING = 3;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct WIN32_FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;

            public long ToFileTimeUtc()
            {
                return (((long)dwHighDateTime) << 32) | ((long)dwLowDateTime & 0xFFFFFFFFL);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathNameW(string lpszShortPath, [Out] StringBuilder lpszLongPath, uint cchBuffer);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            IntPtr hFile,
            [Out] StringBuilder lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(
            IntPtr hProcess,
            out WIN32_FILETIME lpCreationTime,
            out WIN32_FILETIME lpExitTime,
            out WIN32_FILETIME lpKernelTime,
            out WIN32_FILETIME lpUserTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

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
                    if (Directory.Exists(lockPath) || sw.ElapsedMilliseconds >= Math.Min(timeoutMs, 1000))
                    {
                        return null;
                    }
                    Thread.Sleep(150);
                }
            }
        }

        public static RunningStatus CheckRunning(string knownAntigravityExePath)
        {
            return CheckRunning(knownAntigravityExePath, ProfileStore.GetDefaultRootDir());
        }

        internal static RunningStatus CheckRunning(string knownAntigravityExePath, string registryRootDir)
        {
            var status = new RunningStatus();
            HashSet<int> tempLsPids = LanguageServerQuota.LoadTempPids(registryRootDir);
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

            Process[] all = null;
            for (int attempt = 0; attempt < 2 && all == null; attempt++)
            {
                try
                {
                    all = Process.GetProcesses();
                }
                catch
                {
                    if (attempt == 0) Thread.Sleep(100);
                }
            }
            if (all == null)
            {
                status.EnumerationFailed = true;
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
                            else if (string.IsNullOrEmpty(expectedInstallDir) &&
                                     path.IndexOf("\\antigravity\\resources\\bin\\language_server", StringComparison.OrdinalIgnoreCase) >= 0)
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
            if (p == null || expected == null || expected.StartTicksUtc <= 0) return false;
            try
            {
                if (!string.Equals(p.ProcessName, expected.ProcessName, StringComparison.OrdinalIgnoreCase))
                    return false;
                long actual = TryGetStartTicksUtc(p);
                if (actual <= 0 || Math.Abs(actual - expected.StartTicksUtc) > TimeSpan.TicksPerMillisecond * 50)
                    return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool CloseAntigravityGracefully(string knownAntigravityExePath, int waitMs, bool allowForceKill, out string errorMessage)
        {
            bool enumerationFailed;
            return CloseAntigravityGracefully(knownAntigravityExePath, waitMs, allowForceKill, out errorMessage, out enumerationFailed);
        }

        public static bool CloseAntigravityGracefully(string knownAntigravityExePath, int waitMs, bool allowForceKill, out string errorMessage, out bool enumerationFailed)
        {
            errorMessage = null;
            enumerationFailed = false;
            RunningStatus initial = CheckRunning(knownAntigravityExePath);
            if (initial.EnumerationFailed)
            {
                enumerationFailed = true;
                errorMessage = I18n.T(
                    "امکان بررسی پردازه‌های در حال اجرا وجود نداشت. لطفاً وضعیت Antigravity را بررسی و دوباره تلاش کنید.",
                    "Could not inspect running processes. Please check Antigravity and try again."
                );
                return false;
            }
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

            bool lastGracefulPollEnumFailed = false;
            if (signaled > 0 || !allowForceKill)
            {
                int effectiveWait = signaled > 0 ? waitMs : Math.Min(waitMs, 1500);
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < effectiveWait)
                {
                    RunningStatus poll = CheckRunning(knownAntigravityExePath);
                    if (poll.EnumerationFailed)
                    {
                        lastGracefulPollEnumFailed = true;
                    }
                    else
                    {
                        lastGracefulPollEnumFailed = false;
                        if (!poll.IsRunning) return true;
                    }
                    Thread.Sleep(250);
                }
            }

            if (!allowForceKill)
            {
                enumerationFailed = lastGracefulPollEnumFailed;
                errorMessage = lastGracefulPollEnumFailed
                    ? I18n.T(
                        "امکان بررسی پردازه‌های در حال اجرا وجود نداشت. لطفاً وضعیت Antigravity را بررسی و دوباره تلاش کنید.",
                        "Could not inspect running processes. Please check Antigravity and try again."
                    )
                    : I18n.T(
                        "برنامهٔ Antigravity هنوز در حال اجرا است. لطفاً آن را به‌صورت کامل ببندید و دوباره تلاش کنید.",
                        "Antigravity is still running. Please close it completely and try again."
                    );
                return false;
            }

            // Step 2: Signal Kill on remaining verified Antigravity & language_server processes, then wait in parallel
            RunningStatus remaining = CheckRunning(knownAntigravityExePath);
            if (remaining.EnumerationFailed)
            {
                enumerationFailed = true;
                errorMessage = I18n.T(
                    "امکان بررسی پردازه‌های در حال اجرا وجود نداشت. لطفاً وضعیت Antigravity را بررسی و دوباره تلاش کنید.",
                    "Could not inspect running processes. Please check Antigravity and try again."
                );
                return false;
            }
            foreach (TrackedProcess tp in remaining.AntigravityProcesses)
            {
                TryKill(tp);
            }
            foreach (TrackedProcess tp in remaining.LanguageServerProcesses)
            {
                TryKill(tp);
            }

            bool lastKillPollEnumFailed = false;
            Stopwatch killSw = Stopwatch.StartNew();
            while (killSw.ElapsedMilliseconds < 4000)
            {
                RunningStatus poll = CheckRunning(knownAntigravityExePath);
                if (poll.EnumerationFailed)
                {
                    lastKillPollEnumFailed = true;
                }
                else
                {
                    lastKillPollEnumFailed = false;
                    if (!poll.IsRunning) return true;
                }
                Thread.Sleep(200);
            }

            enumerationFailed = lastKillPollEnumFailed;
            errorMessage = lastKillPollEnumFailed
                ? I18n.T(
                    "امکان بررسی پردازه‌های در حال اجرا وجود نداشت. لطفاً وضعیت Antigravity را بررسی و دوباره تلاش کنید.",
                    "Could not inspect running processes. Please check Antigravity and try again."
                )
                : I18n.T(
                    "بعضی از پردازه‌های Antigravity بسته نشدند. لطفاً از Task Manager بررسی کنید.",
                    "Some Antigravity processes did not exit. Please check Task Manager."
                );
            return false;
        }

        private static void TryKill(TrackedProcess tp)
        {
            if (tp == null || tp.Pid <= 0 || tp.StartTicksUtc <= 0) return;
            IntPtr hProc = IntPtr.Zero;
            try
            {
                // Pin a single kernel handle across start-time check and TerminateProcess (no PID reuse window)
                hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE, false, (uint)tp.Pid);
                if (hProc == IntPtr.Zero) return;
                WIN32_FILETIME created, exited, kernel, user;
                if (!GetProcessTimes(hProc, out created, out exited, out kernel, out user)) return;
                long actualTicks = DateTime.FromFileTimeUtc(created.ToFileTimeUtc()).Ticks;
                if (Math.Abs(actualTicks - tp.StartTicksUtc) > TimeSpan.TicksPerMillisecond * 50) return;
                TerminateProcess(hProc, 1);
            }
            catch
            {
            }
            finally
            {
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
            }
        }

        private static string TryGetFinalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            IntPtr h = IntPtr.Zero;
            try
            {
                h = CreateFileW(path, 0, FILE_SHARE_READ_WRITE_DELETE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
                if (h == IntPtr.Zero || h == INVALID_HANDLE_VALUE) return null;
                uint needed = GetFinalPathNameByHandleW(h, null, 0, FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
                if (needed == 0 || needed > 32768) return null;
                var sb = new StringBuilder((int)needed + 1);
                uint written = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
                if (written == 0 || written >= sb.Capacity) return null;
                string res = sb.ToString();
                if (res.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                    res = @"\\" + res.Substring(8);
                else if (res.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
                    res = res.Substring(4);
                return res;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (h != IntPtr.Zero && h != INVALID_HANDLE_VALUE) CloseHandle(h);
            }
        }

        internal static string TryGetLongFullPath(string path)
        {
            string full = Path.GetFullPath(path);
            string final = TryGetFinalPath(full);
            if (!string.IsNullOrEmpty(final)) return final;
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
