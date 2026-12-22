using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AntigravitySwitcher
{
    /// <summary>
    /// Native Win32 process launcher for .NET Framework 4.0 that builds a clean,
    /// case-insensitively deduplicated Unicode environment block WITHOUT mutating
    /// the parent process's environment block (preventing data loss on case-duplicate
    /// variables like https_proxy/HTTPS_PROXY and cross-thread races).
    /// Also provides .NET 4.0-compatible bounded stdout/stderr process execution.
    /// </summary>
    internal static class NativeProcess
    {
        private const uint STARTF_USESTDHANDLES = 0x00000100;
        private const uint STARTF_USESHOWWINDOW = 0x00000001;
        private const short SW_HIDE = 0;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        private const int JobObjectExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public bool bInheritHandle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOW
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public IntPtr MinimumWorkingSetSize;
            public IntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public IntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public IntPtr ProcessMemoryLimit;
            public IntPtr JobMemoryLimit;
            public IntPtr PeakProcessMemoryUsed;
            public IntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessW(
            string lpApplicationName,
            StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFOW lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        internal sealed class SpawnedProcess : IDisposable
        {
            private IntPtr _hProcess;
            private IntPtr _hJob;
            private FileStream _stdout;
            private FileStream _stderr;
            private bool _disposed;

            public int Pid { get; private set; }
            public FileStream StandardOutput { get { return _stdout; } }
            public FileStream StandardError { get { return _stderr; } }

            public SpawnedProcess(int pid, IntPtr hProcess, IntPtr hJob, IntPtr stdoutRead, IntPtr stderrRead)
            {
                Pid = pid;
                _hProcess = hProcess;
                _hJob = hJob;
                if (stdoutRead != IntPtr.Zero)
                {
                    _stdout = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(stdoutRead, true), FileAccess.Read, 4096, false);
                }
                if (stderrRead != IntPtr.Zero)
                {
                    _stderr = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(stderrRead, true), FileAccess.Read, 4096, false);
                }
            }

            public bool HasExited
            {
                get
                {
                    if (_hProcess == IntPtr.Zero) return true;
                    return WaitForSingleObject(_hProcess, 0) == 0;
                }
            }

            public int ExitCode
            {
                get
                {
                    if (_hProcess == IntPtr.Zero) return -1;
                    uint code;
                    return GetExitCodeProcess(_hProcess, out code) ? unchecked((int)code) : -1;
                }
            }

            public bool WaitForExit(int timeoutMs)
            {
                if (_hProcess == IntPtr.Zero) return true;
                uint wait = timeoutMs < 0 ? 0xFFFFFFFF : (uint)timeoutMs;
                return WaitForSingleObject(_hProcess, wait) == 0;
            }

            public void Kill()
            {
                if (_hProcess != IntPtr.Zero)
                {
                    try { TerminateProcess(_hProcess, 1); } catch { }
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_stdout != null) { try { _stdout.Dispose(); } catch { } _stdout = null; }
                if (_stderr != null) { try { _stderr.Dispose(); } catch { } _stderr = null; }
                if (_hJob != IntPtr.Zero) { CloseHandle(_hJob); _hJob = IntPtr.Zero; }
                if (_hProcess != IntPtr.Zero) { CloseHandle(_hProcess); _hProcess = IntPtr.Zero; }
            }
        }

        public static string BuildCleanEnvironmentBlockString(IDictionary<string, string> overrides)
        {
            var merged = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                string key = entry.Key as string;
                if (string.IsNullOrEmpty(key)) continue;
                string val = entry.Value == null ? "" : Convert.ToString(entry.Value);
                if (!merged.ContainsKey(key))
                {
                    merged[key] = val;
                }
            }
            if (overrides != null)
            {
                foreach (KeyValuePair<string, string> kv in overrides)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    merged[kv.Key] = kv.Value ?? "";
                }
            }
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in merged)
            {
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
            }
            sb.Append('\0');
            return sb.ToString();
        }

        private static IntPtr AllocEnvironmentBlock(IDictionary<string, string> overrides)
        {
            string block = BuildCleanEnvironmentBlockString(overrides);
            byte[] bytes = Encoding.Unicode.GetBytes(block);
            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            return ptr;
        }

        private static IntPtr CreateKillOnCloseJob()
        {
            IntPtr hJob = CreateJobObjectW(IntPtr.Zero, null);
            if (hJob == IntPtr.Zero) return IntPtr.Zero;
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                {
                    LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                }
            };
            int len = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            IntPtr ptr = Marshal.AllocHGlobal(len);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                if (!SetInformationJobObject(hJob, JobObjectExtendedLimitInformation, ptr, (uint)len))
                {
                    CloseHandle(hJob);
                    return IntPtr.Zero;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return hJob;
        }

        public static string QuoteArg(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\n', '\r' }) < 0)
            {
                return arg;
            }
            var sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static void StartDetachedWithCleanEnv(string exePath, string arguments, string workingDirectory, IDictionary<string, string> envOverrides)
        {
            var cmd = new StringBuilder();
            cmd.Append(QuoteArg(exePath));
            if (!string.IsNullOrEmpty(arguments)) cmd.Append(' ').Append(arguments);

            var si = new STARTUPINFOW();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFOW));
            si.dwFlags = (int)STARTF_USESHOWWINDOW;
            si.wShowWindow = SW_HIDE;

            IntPtr pEnv = AllocEnvironmentBlock(envOverrides);
            try
            {
                PROCESS_INFORMATION pi;
                bool ok = CreateProcessW(
                    exePath,
                    cmd,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW,
                    pEnv,
                    string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                    ref si,
                    out pi);
                if (!ok)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessW failed.");
                }
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            }
            finally
            {
                Marshal.FreeHGlobal(pEnv);
            }
        }

        public static SpawnedProcess StartRedirectedWithCleanEnv(string exePath, string arguments, string workingDirectory, IDictionary<string, string> envOverrides)
        {
            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)),
                bInheritHandle = true,
                lpSecurityDescriptor = IntPtr.Zero
            };
            IntPtr stdoutRead = IntPtr.Zero, stdoutWrite = IntPtr.Zero;
            IntPtr stderrRead = IntPtr.Zero, stderrWrite = IntPtr.Zero;
            IntPtr pEnv = IntPtr.Zero;
            IntPtr hJob = IntPtr.Zero;
            bool started = false;

            try
            {
                if (!CreatePipe(out stdoutRead, out stdoutWrite, ref sa, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!CreatePipe(out stderrRead, out stderrWrite, ref sa, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                SetHandleInformation(stdoutRead, HANDLE_FLAG_INHERIT, 0);
                SetHandleInformation(stderrRead, HANDLE_FLAG_INHERIT, 0);

                var cmd = new StringBuilder();
                cmd.Append(QuoteArg(exePath));
                if (!string.IsNullOrEmpty(arguments)) cmd.Append(' ').Append(arguments);

                var si = new STARTUPINFOW();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFOW));
                si.dwFlags = (int)(STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW);
                si.wShowWindow = SW_HIDE;
                si.hStdInput = IntPtr.Zero;
                si.hStdOutput = stdoutWrite;
                si.hStdError = stderrWrite;

                pEnv = AllocEnvironmentBlock(envOverrides);
                PROCESS_INFORMATION pi;
                started = CreateProcessW(
                    exePath,
                    cmd,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW,
                    pEnv,
                    string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                    ref si,
                    out pi);

                int err = Marshal.GetLastWin32Error();
                CloseHandle(stdoutWrite); stdoutWrite = IntPtr.Zero;
                CloseHandle(stderrWrite); stderrWrite = IntPtr.Zero;

                if (!started)
                {
                    throw new Win32Exception(err, "CreateProcessW failed.");
                }

                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                hJob = CreateKillOnCloseJob();
                if (hJob != IntPtr.Zero)
                {
                    try { AssignProcessToJobObject(hJob, pi.hProcess); } catch { }
                }
                IntPtr sr = stdoutRead; stdoutRead = IntPtr.Zero;
                IntPtr er = stderrRead; stderrRead = IntPtr.Zero;
                IntPtr hj = hJob; hJob = IntPtr.Zero;
                return new SpawnedProcess(pi.dwProcessId, pi.hProcess, hj, sr, er);
            }
            finally
            {
                if (pEnv != IntPtr.Zero) Marshal.FreeHGlobal(pEnv);
                if (stdoutWrite != IntPtr.Zero) CloseHandle(stdoutWrite);
                if (stderrWrite != IntPtr.Zero) CloseHandle(stderrWrite);
                if (stdoutRead != IntPtr.Zero) CloseHandle(stdoutRead);
                if (stderrRead != IntPtr.Zero) CloseHandle(stderrRead);
                if (hJob != IntPtr.Zero) CloseHandle(hJob);
            }
        }

        /// <summary>
        /// .NET 4.0-compatible bounded stdout/stderr process runner (replaces async stream read APIs).
        /// Returns -2 on timeout, -1 if process failed to start, otherwise process exit code.
        /// </summary>
        public static int RunBoundedProcess(string fileName, string args, int timeoutMs, int maxOutputBytes, out string stdout, out string stderr)
        {
            stdout = "";
            stderr = "";
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using (var proc = Process.Start(psi))
            {
                if (proc == null) return -1;
                string outBuf = "";
                string errBuf = "";
                var outThread = new Thread(delegate()
                {
                    try { outBuf = ReadStreamBounded(proc.StandardOutput.BaseStream, maxOutputBytes); }
                    catch { }
                });
                var errThread = new Thread(delegate()
                {
                    try { errBuf = ReadStreamBounded(proc.StandardError.BaseStream, maxOutputBytes); }
                    catch { }
                });
                outThread.IsBackground = true;
                errThread.IsBackground = true;
                outThread.Start();
                errThread.Start();

                if (!proc.WaitForExit(timeoutMs))
                {
                    try
                    {
                        string taskkill = Path.Combine(Environment.SystemDirectory, "taskkill.exe");
                        using (var tk = Process.Start(new ProcessStartInfo
                        {
                            FileName = File.Exists(taskkill) ? taskkill : "taskkill.exe",
                            Arguments = "/T /F /PID " + proc.Id,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        }))
                        {
                            if (tk != null && !tk.WaitForExit(3000))
                            {
                                try { tk.Kill(); } catch { }
                            }
                        }
                    }
                    catch { }
                    try { if (!proc.HasExited) { proc.Kill(); proc.WaitForExit(2000); } } catch { }
                    outThread.Join(500);
                    errThread.Join(500);
                    stdout = outBuf;
                    stderr = errBuf;
                    return -2;
                }

                outThread.Join(1500);
                errThread.Join(1500);
                stdout = outBuf;
                stderr = errBuf;
                return proc.ExitCode;
            }
        }

        private static string ReadStreamBounded(Stream stream, int maxBytes)
        {
            if (stream == null) return "";
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int total = 0;
                while (true)
                {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    if (total < maxBytes)
                    {
                        int keep = Math.Min(read, maxBytes - total);
                        ms.Write(buffer, 0, keep);
                        total += keep;
                    }
                    // Continue draining remaining bytes so the child never blocks on a full pipe
                }
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }
    }
}
