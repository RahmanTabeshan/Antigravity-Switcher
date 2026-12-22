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
        private const uint CREATE_SUSPENDED = 0x00000004;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint CREATE_NO_WINDOW = 0x08000000;
        private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
        private const int PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x00020002;
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint STILL_ACTIVE = 259;

        private static readonly object PipeSpawnLock = new object();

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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFOEXW
        {
            public STARTUPINFOW StartupInfo;
            public IntPtr lpAttributeList;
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

        [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessExW(
            string lpApplicationName,
            StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFOEXW lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool InitializeProcThreadAttributeList(
            IntPtr lpAttributeList,
            int dwAttributeCount,
            uint dwFlags,
            ref IntPtr lpSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UpdateProcThreadAttribute(
            IntPtr lpAttributeList,
            uint dwFlags,
            IntPtr attribute,
            IntPtr lpValue,
            IntPtr cbSize,
            IntPtr lpPreviousValue,
            IntPtr lpReturnSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr hThread);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        internal sealed class SafeKernelHandle : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
        {
            public SafeKernelHandle(IntPtr preexistingHandle)
                : base(true)
            {
                SetHandle(preexistingHandle);
            }

            protected override bool ReleaseHandle()
            {
                return CloseHandle(handle);
            }
        }

        internal sealed class SpawnedProcess : IDisposable
        {
            private readonly object _handleLock = new object();
            private SafeKernelHandle _hProcess;
            private SafeKernelHandle _hJob;
            private FileStream _stdout;
            private FileStream _stderr;
            private bool _disposed;

            public int Pid { get; private set; }
            public FileStream StandardOutput { get { return _stdout; } }
            public FileStream StandardError { get { return _stderr; } }

            internal SpawnedProcess(int pid, SafeKernelHandle hProcess, SafeKernelHandle hJob, FileStream stdout, FileStream stderr)
            {
                Pid = pid;
                _hProcess = hProcess;
                _hJob = hJob;
                _stdout = stdout;
                _stderr = stderr;
            }

            public bool HasExited
            {
                get
                {
                    lock (_handleLock)
                    {
                        if (_hProcess == null || _hProcess.IsInvalid || _hProcess.IsClosed) return true;
                        bool added = false;
                        try
                        {
                            _hProcess.DangerousAddRef(ref added);
                            return WaitForSingleObject(_hProcess.DangerousGetHandle(), 0) == 0;
                        }
                        catch (ObjectDisposedException) { return true; }
                        finally
                        {
                            if (added) _hProcess.DangerousRelease();
                        }
                    }
                }
            }

            public int ExitCode
            {
                get
                {
                    lock (_handleLock)
                    {
                        if (_hProcess == null || _hProcess.IsInvalid || _hProcess.IsClosed) return -1;
                        bool added = false;
                        try
                        {
                            _hProcess.DangerousAddRef(ref added);
                            IntPtr h = _hProcess.DangerousGetHandle();
                            if (WaitForSingleObject(h, 0) != 0) return -1;
                            uint code;
                            if (!GetExitCodeProcess(h, out code)) return -1;
                            return unchecked((int)code);
                        }
                        catch (ObjectDisposedException) { return -1; }
                        finally
                        {
                            if (added) _hProcess.DangerousRelease();
                        }
                    }
                }
            }

            public bool WaitForExit(int timeoutMs)
            {
                SafeKernelHandle procHandle;
                bool added = false;
                lock (_handleLock)
                {
                    procHandle = _hProcess;
                    if (procHandle == null || procHandle.IsInvalid || procHandle.IsClosed) return true;
                    try
                    {
                        procHandle.DangerousAddRef(ref added);
                    }
                    catch (ObjectDisposedException)
                    {
                        return true;
                    }
                }
                try
                {
                    uint wait = timeoutMs < 0 ? 0xFFFFFFFF : (uint)timeoutMs;
                    return WaitForSingleObject(procHandle.DangerousGetHandle(), wait) == 0;
                }
                finally
                {
                    if (added) procHandle.DangerousRelease();
                }
            }

            public void Kill()
            {
                lock (_handleLock)
                {
                    if (_hJob != null && !_hJob.IsInvalid && !_hJob.IsClosed)
                    {
                        bool added = false;
                        try
                        {
                            _hJob.DangerousAddRef(ref added);
                            TerminateJobObject(_hJob.DangerousGetHandle(), 1);
                        }
                        catch { }
                        finally { if (added) _hJob.DangerousRelease(); }
                    }
                    if (_hProcess != null && !_hProcess.IsInvalid && !_hProcess.IsClosed)
                    {
                        bool added = false;
                        try
                        {
                            _hProcess.DangerousAddRef(ref added);
                            TerminateProcess(_hProcess.DangerousGetHandle(), 1);
                        }
                        catch { }
                        finally { if (added) _hProcess.DangerousRelease(); }
                    }
                }
            }

            public void Dispose()
            {
                lock (_handleLock)
                {
                    if (_disposed) return;
                    _disposed = true;
                    if (_stdout != null) { try { _stdout.Dispose(); } catch { } _stdout = null; }
                    if (_stderr != null) { try { _stderr.Dispose(); } catch { } _stderr = null; }
                    if (_hJob != null) { try { _hJob.Dispose(); } catch { } _hJob = null; }
                    if (_hProcess != null) { try { _hProcess.Dispose(); } catch { } _hProcess = null; }
                }
            }
        }

        public static string BuildCleanEnvironmentBlockString(IDictionary<string, string> overrides)
        {
            // Collect raw entries and sort deterministically by Ordinal key so case-duplicate
            // winners (e.g. HTTPS_PROXY vs https_proxy) do not depend on Hashtable bucket order.
            var rawEntries = new List<KeyValuePair<string, string>>();
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                string key = entry.Key as string;
                if (!IsValidEnvKey(key)) continue;
                string val = entry.Value == null ? "" : Convert.ToString(entry.Value);
                if (val.IndexOf('\0') >= 0) continue;
                rawEntries.Add(new KeyValuePair<string, string>(key, val));
            }
            rawEntries.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return string.CompareOrdinal(a.Key, b.Key);
            });

            var merged = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in rawEntries)
            {
                if (!merged.ContainsKey(kv.Key))
                {
                    merged[kv.Key] = kv.Value;
                }
            }
            if (overrides != null)
            {
                foreach (KeyValuePair<string, string> kv in overrides)
                {
                    if (!IsValidEnvKey(kv.Key)) continue;
                    if (kv.Value == null)
                    {
                        merged.Remove(kv.Key);
                        continue;
                    }
                    if (kv.Value.IndexOf('\0') >= 0) continue;
                    merged[kv.Key] = kv.Value;
                }
            }

            if (merged.Count == 0)
            {
                // Empty Unicode environment block must still be double-NUL terminated
                return "\0\0";
            }

            var sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in merged)
            {
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
            }
            sb.Append('\0');
            return sb.ToString();
        }

        private static bool IsValidEnvKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.IndexOf('\0') >= 0) return false;
            // Allow hidden drive-cwd keys starting with '=', disallow '=' anywhere else
            int eqIdx = key.IndexOf('=', key[0] == '=' ? 1 : 0);
            return eqIdx < 0;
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

            string appName = (!string.IsNullOrEmpty(exePath) && Path.IsPathRooted(exePath)) ? exePath : null;
            IntPtr pEnv = AllocEnvironmentBlock(envOverrides);
            try
            {
                PROCESS_INFORMATION pi;
                bool ok = CreateProcessW(
                    appName,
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

        public static SpawnedProcess StartRedirectedWithCleanEnv(
            string exePath,
            string arguments,
            string workingDirectory,
            IDictionary<string, string> envOverrides,
            Action<int> onCreatedBeforeResume = null)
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
            IntPtr hProcess = IntPtr.Zero;
            IntPtr hThread = IntPtr.Zero;
            IntPtr attrList = IntPtr.Zero;
            bool attrInitialized = false;
            GCHandle handleListPin = default(GCHandle);
            bool handleListPinned = false;
            bool handedOff = false;

            try
            {
                int pid = 0;
                int createErr = 0;
                bool started = false;

                var cmd = new StringBuilder();
                cmd.Append(QuoteArg(exePath));
                if (!string.IsNullOrEmpty(arguments)) cmd.Append(' ').Append(arguments);
                string appName = (!string.IsNullOrEmpty(exePath) && Path.IsPathRooted(exePath)) ? exePath : null;
                pEnv = AllocEnvironmentBlock(envOverrides);

                lock (PipeSpawnLock)
                {
                    if (!CreatePipe(out stdoutRead, out stdoutWrite, ref sa, 0))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    if (!CreatePipe(out stderrRead, out stderrWrite, ref sa, 0))
                        throw new Win32Exception(Marshal.GetLastWin32Error());

                    if (!SetHandleInformation(stdoutRead, HANDLE_FLAG_INHERIT, 0))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "SetHandleInformation failed for stdout read pipe.");
                    if (!SetHandleInformation(stderrRead, HANDLE_FLAG_INHERIT, 0))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "SetHandleInformation failed for stderr read pipe.");

                    uint baseFlags = CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW;
                    var si = new STARTUPINFOW();
                    si.cb = Marshal.SizeOf(typeof(STARTUPINFOW));
                    si.dwFlags = (int)(STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW);
                    si.wShowWindow = SW_HIDE;
                    si.hStdInput = IntPtr.Zero;
                    si.hStdOutput = stdoutWrite;
                    si.hStdError = stderrWrite;

                    PROCESS_INFORMATION pi;
                    // Use PROC_THREAD_ATTRIBUTE_HANDLE_LIST (Vista+) so ONLY stdoutWrite/stderrWrite are inherited
                    IntPtr attrSize = IntPtr.Zero;
                    try
                    {
                        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
                    }
                    catch (EntryPointNotFoundException)
                    {
                        attrSize = IntPtr.Zero;
                    }
                    if (attrSize != IntPtr.Zero)
                    {
                        attrList = Marshal.AllocHGlobal(attrSize);
                        if (InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                        {
                            attrInitialized = true;
                            IntPtr[] handlesToInherit = new IntPtr[] { stdoutWrite, stderrWrite };
                            handleListPin = GCHandle.Alloc(handlesToInherit, GCHandleType.Pinned);
                            handleListPinned = true;
                            if (!UpdateProcThreadAttribute(
                                attrList,
                                0,
                                (IntPtr)PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                                handleListPin.AddrOfPinnedObject(),
                                (IntPtr)(handlesToInherit.Length * IntPtr.Size),
                                IntPtr.Zero,
                                IntPtr.Zero))
                            {
                                DeleteProcThreadAttributeList(attrList);
                                attrInitialized = false;
                                Marshal.FreeHGlobal(attrList);
                                attrList = IntPtr.Zero;
                            }
                        }
                        else
                        {
                            Marshal.FreeHGlobal(attrList);
                            attrList = IntPtr.Zero;
                        }
                    }

                    if (attrInitialized)
                    {
                        var siEx = new STARTUPINFOEXW();
                        siEx.StartupInfo = si;
                        siEx.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEXW));
                        siEx.lpAttributeList = attrList;
                        started = CreateProcessExW(
                            appName,
                            cmd,
                            IntPtr.Zero,
                            IntPtr.Zero,
                            true,
                            baseFlags | EXTENDED_STARTUPINFO_PRESENT,
                            pEnv,
                            string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                            ref siEx,
                            out pi);
                    }
                    else
                    {
                        started = CreateProcessW(
                            appName,
                            cmd,
                            IntPtr.Zero,
                            IntPtr.Zero,
                            true,
                            baseFlags,
                            pEnv,
                            string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                            ref si,
                            out pi);
                    }

                    createErr = Marshal.GetLastWin32Error();
                    CloseHandle(stdoutWrite); stdoutWrite = IntPtr.Zero;
                    CloseHandle(stderrWrite); stderrWrite = IntPtr.Zero;

                    if (started)
                    {
                        hProcess = pi.hProcess;
                        hThread = pi.hThread;
                        pid = pi.dwProcessId;
                    }
                }

                if (!started)
                {
                    throw new Win32Exception(createErr, "CreateProcessW failed.");
                }

                // Assign while suspended so no child process can escape the job
                hJob = CreateKillOnCloseJob();
                if (hJob != IntPtr.Zero)
                {
                    if (!AssignProcessToJobObject(hJob, hProcess))
                    {
                        int jobErr = Marshal.GetLastWin32Error();
                        Program.LogStep("AssignProcessToJobObject failed err=" + jobErr);
                        CloseHandle(hJob);
                        hJob = IntPtr.Zero;
                    }
                }

                if (onCreatedBeforeResume != null)
                {
                    onCreatedBeforeResume(pid);
                }

                if (ResumeThread(hThread) == 0xFFFFFFFF)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "ResumeThread failed.");
                }
                CloseHandle(hThread); hThread = IntPtr.Zero;

                FileStream stdoutStream = null;
                FileStream stderrStream = null;
                Microsoft.Win32.SafeHandles.SafeFileHandle safeOut = null;
                Microsoft.Win32.SafeHandles.SafeFileHandle safeErr = null;
                SafeKernelHandle safeProc = null;
                SafeKernelHandle safeJob = null;
                try
                {
                    if (stdoutRead != IntPtr.Zero)
                    {
                        safeOut = new Microsoft.Win32.SafeHandles.SafeFileHandle(stdoutRead, true);
                        stdoutRead = IntPtr.Zero;
                        stdoutStream = new FileStream(safeOut, FileAccess.Read, 4096, false);
                        safeOut = null;
                    }
                    if (stderrRead != IntPtr.Zero)
                    {
                        safeErr = new Microsoft.Win32.SafeHandles.SafeFileHandle(stderrRead, true);
                        stderrRead = IntPtr.Zero;
                        stderrStream = new FileStream(safeErr, FileAccess.Read, 4096, false);
                        safeErr = null;
                    }
                    safeProc = new SafeKernelHandle(hProcess);
                    hProcess = IntPtr.Zero;
                    if (hJob != IntPtr.Zero)
                    {
                        safeJob = new SafeKernelHandle(hJob);
                        hJob = IntPtr.Zero;
                    }
                    var spawned = new SpawnedProcess(pid, safeProc, safeJob, stdoutStream, stderrStream);
                    handedOff = true;
                    return spawned;
                }
                catch
                {
                    if (stdoutStream != null) { try { stdoutStream.Dispose(); } catch { } }
                    if (stderrStream != null) { try { stderrStream.Dispose(); } catch { } }
                    if (safeOut != null) { try { safeOut.Dispose(); } catch { } }
                    if (safeErr != null) { try { safeErr.Dispose(); } catch { } }
                    if (safeJob != null)
                    {
                        try { TerminateJobObject(safeJob.DangerousGetHandle(), 1); } catch { }
                        try { safeJob.Dispose(); } catch { }
                    }
                    if (safeProc != null)
                    {
                        try { TerminateProcess(safeProc.DangerousGetHandle(), 1); } catch { }
                        try { safeProc.Dispose(); } catch { }
                    }
                    throw;
                }
            }
            finally
            {
                if (attrInitialized && attrList != IntPtr.Zero) { try { DeleteProcThreadAttributeList(attrList); } catch { } }
                if (handleListPinned) { try { handleListPin.Free(); } catch { } }
                if (attrList != IntPtr.Zero) Marshal.FreeHGlobal(attrList);
                if (pEnv != IntPtr.Zero) Marshal.FreeHGlobal(pEnv);
                if (stdoutWrite != IntPtr.Zero) CloseHandle(stdoutWrite);
                if (stderrWrite != IntPtr.Zero) CloseHandle(stderrWrite);
                if (stdoutRead != IntPtr.Zero) CloseHandle(stdoutRead);
                if (stderrRead != IntPtr.Zero) CloseHandle(stderrRead);
                if (!handedOff)
                {
                    if (hJob != IntPtr.Zero)
                    {
                        try { TerminateJobObject(hJob, 1); } catch { }
                        CloseHandle(hJob);
                    }
                    if (hProcess != IntPtr.Zero)
                    {
                        try { TerminateProcess(hProcess, 1); } catch { }
                        CloseHandle(hProcess);
                    }
                    if (hThread != IntPtr.Zero) CloseHandle(hThread);
                }
            }
        }

        internal static string DecodeUtf8Trimmed(byte[] raw, int length, bool wasTruncated)
        {
            if (raw == null || length <= 0) return "";
            int len = Math.Min(length, raw.Length);
            if (wasTruncated && len > 0)
            {
                // Avoid splitting a multi-byte UTF-8 sequence at the cap boundary
                int trim = len;
                while (trim > 0 && (raw[trim - 1] & 0xC0) == 0x80) trim--;
                if (trim > 0 && (raw[trim - 1] & 0x80) != 0 && (len - trim) < 4)
                {
                    int seqLen = 1;
                    byte lead = raw[trim - 1];
                    if ((lead & 0xE0) == 0xC0) seqLen = 2;
                    else if ((lead & 0xF0) == 0xE0) seqLen = 3;
                    else if ((lead & 0xF8) == 0xF0) seqLen = 4;
                    if ((len - (trim - 1)) < seqLen) len = trim - 1;
                }
            }
            return Encoding.UTF8.GetString(raw, 0, len);
        }

        /// <summary>
        /// .NET 4.0-compatible bounded stdout/stderr process runner (replaces async stream read APIs).
        /// Returns -2 on timeout, -1 if process failed to start, otherwise process exit code.
        /// </summary>
        public static int RunBoundedProcess(string fileName, string args, int timeoutMs, int maxOutputBytes, out string stdout, out string stderr)
        {
            if (timeoutMs <= 0) throw new ArgumentOutOfRangeException("timeoutMs");
            if (maxOutputBytes < 0) throw new ArgumentOutOfRangeException("maxOutputBytes");

            stdout = "";
            stderr = "";
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process startedProc;
            lock (PipeSpawnLock)
            {
                startedProc = Process.Start(psi);
            }
            using (var proc = startedProc)
            {
                if (proc == null) return -1;
                var outState = new BoundedCapture(maxOutputBytes);
                var errState = new BoundedCapture(maxOutputBytes);
                var outThread = new Thread(delegate() { ReadStreamBounded(proc.StandardOutput.BaseStream, outState); });
                var errThread = new Thread(delegate() { ReadStreamBounded(proc.StandardError.BaseStream, errState); });
                outThread.IsBackground = true;
                errThread.IsBackground = true;
                outThread.Start();
                errThread.Start();

                if (!proc.WaitForExit(timeoutMs))
                {
                    try
                    {
                        if (!proc.HasExited)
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
                                if (tk != null && !tk.WaitForExit(2000))
                                {
                                    try { tk.Kill(); } catch { }
                                }
                            }
                        }
                    }
                    catch { }
                    try { if (!proc.HasExited) { proc.Kill(); proc.WaitForExit(1500); } } catch { }
                    outThread.Join(500);
                    errThread.Join(500);
                    stdout = outState.Snapshot();
                    stderr = errState.Snapshot();
                    return -2;
                }

                outThread.Join(1500);
                errThread.Join(1500);
                stdout = outState.Snapshot();
                stderr = errState.Snapshot();
                return proc.ExitCode;
            }
        }

        private sealed class BoundedCapture
        {
            private readonly object _sync = new object();
            private readonly MemoryStream _ms = new MemoryStream();
            private readonly int _maxBytes;
            private int _total;
            private bool _truncated;

            public BoundedCapture(int maxBytes)
            {
                _maxBytes = maxBytes;
            }

            public void Append(byte[] buffer, int count)
            {
                if (count <= 0) return;
                lock (_sync)
                {
                    if (_total < _maxBytes)
                    {
                        int keep = Math.Min(count, _maxBytes - _total);
                        _ms.Write(buffer, 0, keep);
                        _total += keep;
                        if (count > keep) _truncated = true;
                    }
                    else
                    {
                        _truncated = true;
                    }
                }
            }

            public string Snapshot()
            {
                lock (_sync)
                {
                    return DecodeUtf8Trimmed(_ms.GetBuffer(), (int)_ms.Length, _truncated);
                }
            }
        }

        private static void ReadStreamBounded(Stream stream, BoundedCapture capture)
        {
            if (stream == null || capture == null) return;
            try
            {
                byte[] buffer = new byte[8192];
                while (true)
                {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    capture.Append(buffer, read);
                }
            }
            catch
            {
            }
        }
    }
}
