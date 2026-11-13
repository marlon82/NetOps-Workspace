using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class ConPtySession : IDisposable
    {
        private SafeFileHandle inputWrite;
        private SafeFileHandle outputRead;
        private FileStream inputStream;
        private readonly BlockingCollection<byte[]> inputQueue = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>());
        private Task inputWriter;
        private IntPtr pseudoConsole;
        private IntPtr attributeList;
        private IntPtr processHandle;
        private IntPtr threadHandle;
        private IntPtr jobHandle;
        private bool disposed;
        public bool IsRunning { get; private set; }
        public event Action<string> Output;
        public event Action<string> InputSent;
        public event Action<int> Exited;

        public void Start(string commandLine, string workingDirectory, short columns = 140, short rows = 40)
        {
            if (pseudoConsole != IntPtr.Zero) throw new InvalidOperationException("The terminal session is already running.");
            if (!CreatePipe(out var inputRead, out inputWrite, IntPtr.Zero, 0) || !CreatePipe(out outputRead, out var outputWrite, IntPtr.Zero, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create ConPTY pipes.");
            try
            {
                var result = CreatePseudoConsole(new Coord { X = columns, Y = rows }, inputRead, outputWrite, 0, out pseudoConsole);
                if (result != 0) throw new Win32Exception(result, "Could not create the Windows pseudoconsole.");
                var size = IntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
                attributeList = Marshal.AllocHGlobal(size);
                if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not initialize the ConPTY process attributes.");
                if (!UpdateProcThreadAttribute(attributeList, 0, (IntPtr)0x00020016, pseudoConsole, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not attach the process to ConPTY.");
                var startup = new StartupInfoEx { StartupInfo = new StartupInfo { cb = Marshal.SizeOf<StartupInfoEx>() }, lpAttributeList = attributeList };
                var processSecurity = new SecurityAttributes { nLength = Marshal.SizeOf<SecurityAttributes>() };
                var threadSecurity = new SecurityAttributes { nLength = Marshal.SizeOf<SecurityAttributes>() };
                const uint ExtendedStartupInfoPresent = 0x00080000;
                const uint CreateUnicodeEnvironment = 0x00000400;
                const uint CreateSuspended = 0x00000004;
                var creationFlags = ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateSuspended;
                if (!CreateProcess(null, new StringBuilder(commandLine), ref processSecurity, ref threadSecurity, false, creationFlags, IntPtr.Zero, workingDirectory, ref startup, out var process)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not start ACLI in the integrated terminal.");
                processHandle = process.hProcess; threadHandle = process.hThread;
                // Keep ACLI and every helper it starts (ssh, cmd, plink, ...) in one
                // lifetime scope. Closing only the pseudoconsole can otherwise leave a
                // helper racing its startup while the terminal window is being torn
                // down, which may surface as a cmd.exe 0xc0000142 application error.
                jobHandle = CreateKillOnCloseJob(process.hProcess);
                try
                {
                    // Configure the newly created pseudo console before ACLI/Perl can
                    // emit the Linux UTF-8 banner. Otherwise Windows may decode it
                    // using the inherited OEM code page and produce mojibake.
                    ConfigureUtf8Console(unchecked((uint)process.dwProcessId));
                }
                finally
                {
                    ResumeThread(process.hThread);
                }
                IsRunning = true;
            }
            finally { inputRead?.Dispose(); outputWrite?.Dispose(); }
            // A one-byte buffer disables FileStream's managed write buffering. Each
            // queued keyboard batch reaches ConPTY immediately without FlushFileBuffers.
            inputStream = new FileStream(inputWrite, FileAccess.Write, 1, false);
            inputWriter = Task.Factory.StartNew(WriteInput, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _ = Task.Factory.StartNew(ReadOutput, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _ = Task.Factory.StartNew(WaitForProcess, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public void Write(string value)
        {
            if (disposed || inputStream == null || string.IsNullOrEmpty(value)) return;
            var bytes = Encoding.UTF8.GetBytes(value);
            // Keyboard input, multi-command routing and automatic terminal actions can
            // arrive from different threads. A single FIFO writer keeps fast editing
            // sequences (for example Backspace followed immediately by text) in their
            // original order and avoids concurrent writes to the ConPTY input pipe.
            try { inputQueue.Add(bytes); } catch (InvalidOperationException) { }
        }
        private void WriteInput()
        {
            try
            {
                foreach (var bytes in inputQueue.GetConsumingEnumerable())
                {
                    // Preserve the boundary between keyboard events. In particular,
                    // TAB must reach ACLI/the device before a following character;
                    // merging both writes can make remote command completion appear
                    // intermittent when the user continues typing quickly. Paste
                    // operations already enqueue their text as one larger item.
                    inputStream.Write(bytes, 0, bytes.Length);
                    InputSent?.Invoke(Encoding.UTF8.GetString(bytes));
                }
            }
            catch (Exception) when (disposed) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }
        public void Resize(short columns, short rows)
        {
            if (pseudoConsole == IntPtr.Zero || columns < 2 || rows < 2) return;
            ResizePseudoConsole(pseudoConsole, new Coord { X = columns, Y = rows });
        }
        private void ReadOutput()
        {
            var buffer = new byte[4096];
            var decoder = Encoding.UTF8.GetDecoder();
            var characters = new char[4096];
            try { while (!disposed && ReadFile(outputRead, buffer, buffer.Length, out var read, IntPtr.Zero) && read > 0) { var count = decoder.GetChars(buffer, 0, (int)read, characters, 0, false); if (count > 0) Output?.Invoke(new string(characters, 0, count)); } }
            catch (Exception) when (disposed) { }
            catch (Exception ex) { Output?.Invoke("\r\n[Terminal output error: " + ex.Message + "]\r\n"); }
        }
        private void WaitForProcess()
        {
            if (processHandle == IntPtr.Zero) return;
            WaitForSingleObject(processHandle, 0xFFFFFFFF);
            GetExitCodeProcess(processHandle, out var code);
            IsRunning = false;
            Exited?.Invoke(unchecked((int)code));
        }

        private static void ConfigureUtf8Console(uint processId)
        {
            if (!AttachConsole(processId)) return;
            try
            {
                SetConsoleCP(65001);
                SetConsoleOutputCP(65001);
            }
            finally
            {
                FreeConsole();
            }
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true; IsRunning = false;
            // No terminal callback may touch WPF controls after their window has
            // entered the close path.
            Output = null;
            InputSent = null;
            Exited = null;
            inputQueue.CompleteAdding();
            try { inputWriter?.Wait(500); } catch { }
            try { inputStream?.Dispose(); } catch { }
            // Stop the complete process tree before closing ConPTY. The job-object
            // path is preferred; TerminateProcess is a fallback for systems where a
            // host policy prevents assigning the child to a job.
            if (jobHandle != IntPtr.Zero)
            {
                try { TerminateJobObject(jobHandle, 0); } catch { }
            }
            else if (processHandle != IntPtr.Zero)
            {
                try { TerminateProcess(processHandle, 0); } catch { }
            }
            if (processHandle != IntPtr.Zero)
            {
                try { WaitForSingleObject(processHandle, 1500); } catch { }
            }
            if (pseudoConsole != IntPtr.Zero) { ClosePseudoConsole(pseudoConsole); pseudoConsole = IntPtr.Zero; }
            try { outputRead?.Dispose(); } catch { }
            try { inputWrite?.Dispose(); } catch { }
            if (threadHandle != IntPtr.Zero) CloseHandle(threadHandle);
            if (processHandle != IntPtr.Zero) CloseHandle(processHandle);
            if (jobHandle != IntPtr.Zero) { CloseHandle(jobHandle); jobHandle = IntPtr.Zero; }
            if (attributeList != IntPtr.Zero) { DeleteProcThreadAttributeList(attributeList); Marshal.FreeHGlobal(attributeList); attributeList = IntPtr.Zero; }
        }

        private static IntPtr CreateKillOnCloseJob(IntPtr process)
        {
            const uint JobObjectLimitKillOnJobClose = 0x00002000;
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;
            var limits = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose
                }
            };
            if (SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>())
                && AssignProcessToJobObject(job, process))
                return job;
            CloseHandle(job);
            return IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)] private struct Coord { public short X; public short Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes { public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct StartupInfo { public int cb; public string lpReserved; public string lpDesktop; public string lpTitle; public int dwX; public int dwY; public int dwXSize; public int dwYSize; public int dwXCountChars; public int dwYCountChars; public int dwFillAttribute; public int dwFlags; public short wShowWindow; public short cbReserved2; public IntPtr lpReserved2; public IntPtr hStdInput; public IntPtr hStdOutput; public IntPtr hStdError; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct StartupInfoEx { public StartupInfo StartupInfo; public IntPtr lpAttributeList; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public IntPtr hProcess; public IntPtr hThread; public int dwProcessId; public int dwThreadId; }
        [StructLayout(LayoutKind.Sequential)] private struct JobObjectBasicLimitInformation { public long PerProcessUserTimeLimit; public long PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize; public UIntPtr MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass; public uint SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOperationCount; public ulong WriteOperationCount; public ulong OtherOperationCount; public ulong ReadTransferCount; public ulong WriteTransferCount; public ulong OtherTransferCount; }
        [StructLayout(LayoutKind.Sequential)] private struct JobObjectExtendedLimitInformation { public JobObjectBasicLimitInformation BasicLimitInformation; public IoCounters IoInfo; public UIntPtr ProcessMemoryLimit; public UIntPtr JobMemoryLimit; public UIntPtr PeakProcessMemoryUsed; public UIntPtr PeakJobMemoryUsed; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attributes, int size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern int ResizePseudoConsole(IntPtr handle, Coord size);
        [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr valueSize, IntPtr previous, IntPtr returnSize);
        [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string application, StringBuilder commandLine, ref SecurityAttributes processAttributes, ref SecurityAttributes threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string currentDirectory, ref StartupInfoEx startupInfo, out ProcessInformation processInformation);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(uint processId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FreeConsole();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleCP(uint codePageId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleOutputCP(uint codePageId);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int informationClass, ref JobObjectExtendedLimitInformation information, uint informationLength);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle handle, byte[] buffer, int bytesToRead, out uint bytesRead, IntPtr overlapped);
    }
}
