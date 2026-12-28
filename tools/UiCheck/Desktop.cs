using System.ComponentModel;
using System.Runtime.InteropServices;

/// <summary>
/// A desktop of Windows that nobody sees, like the one of the screen saver. Windows in it can have the focus and take keys while the user
/// goes on working: nothing gets to the screen, the taskbar or the program in front.
/// </summary>
internal static class Desktop
{
    /// <summary>Runs a program on a new desktop and waits for it. It ends with everything it has started, also if this process is killed.</summary>
    public static int Run(string commandLine)
    {
        var name = $"YtmUiCheck{Environment.ProcessId}";
        var desktop = CreateDesktop(name, 0, 0, 0, GENERIC_ALL, 0);
        if (desktop == 0) throw new Win32Exception();
        var job = CreateJobObject(0, 0);
        var limits = new JobLimits { Flags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<JobLimits>())) throw new Win32Exception();

        var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name };
        if (!CreateProcess(null, new(commandLine), 0, 0, true, CREATE_SUSPENDED, 0, null, ref start, out var process)) throw new Win32Exception();
        AssignProcessToJobObject(job, process.Process);
        ResumeThread(process.Thread);
        WaitForSingleObject(process.Process, uint.MaxValue);
        GetExitCodeProcess(process.Process, out var code);
        CloseHandle(job);
        CloseDesktop(desktop);
        return code;
    }

    /// <summary>This process is on the desktop that is on the screen, where nothing may be disturbed.</summary>
    public static bool IsOfUser
    {
        get
        {
            var name = new char[64];
            return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, name, 128, out var size) && new string(name, 0, size / 2 - 1) == "Default";
        }
    }

    private const uint GENERIC_ALL = 0x10000000, CREATE_SUSPENDED = 4, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    private const int JobObjectExtendedLimitInformation = 9;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public short Show, Reserved2;
        public nint Reserved3, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle, int what, [Out] char[] value, int size, out int needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string? application, System.Text.StringBuilder commandLine, nint process, nint thread, bool inherit, uint flags,
        nint environment, string? directory, ref StartupInfo start, out ProcessInformation information);
    [DllImport("kernel32.dll")] private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static extern nint CreateJobObject(nint security, nint name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int kind, ref JobLimits limits, int size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
}
