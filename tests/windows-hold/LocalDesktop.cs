using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// On a workstation, both the reader and the foreground test window share a temporary input desktop.
internal static class LocalDesktop
{
    private const string DesktopVariable = "FLOATLEAF_TEST_DESKTOP";
    private static readonly string Work = AppDomain.CurrentDomain.BaseDirectory;

    internal static int Run()
    {
        IntPtr original = OpenInputDesktop(0, false, 0x0100); // DESKTOP_SWITCHDESKTOP
        if (original == IntPtr.Zero) throw new Win32Exception();
        string name = "FloatLeaf-test-" + Guid.NewGuid().ToString("N");
        IntPtr desktop = IntPtr.Zero;
        Point pointer;
        bool restorePointer = GetCursorPos(out pointer);
        try {
            desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); // GENERIC_ALL
            if (desktop == IntPtr.Zero || !SwitchDesktop(desktop)) throw new Win32Exception();
            Environment.SetEnvironmentVariable(DesktopVariable, name);
            using (var test = StartOnDesktop(Path.Combine(Work, "HoldTest.exe"), "--dedicated-input-desktop", name)) {
                test.WaitForExit();
                return test.ExitCode;
            }
        } finally {
            try {
                if (!SwitchDesktop(original)) throw new Win32Exception();
                if (restorePointer) SetCursorPos(pointer.X, pointer.Y);
            } finally {
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                CloseDesktop(original);
            }
        }
    }

    internal static void SetLogIfLocal()
    {
        if (Environment.GetEnvironmentVariable(DesktopVariable) == null) return;
        var log = new StreamWriter(Path.Combine(Work, "local-test.log")) { AutoFlush = true };
        Console.SetOut(log);
        Console.SetError(log);
    }

    internal static Process StartReader(string file, string epub, string profile)
    {
        Environment.SetEnvironmentVariable("FLOATLEAF_DATA_DIR", profile);
        string arguments = "\"" + epub + "\"";
        string desktop = Environment.GetEnvironmentVariable(DesktopVariable);
        if (desktop != null) return StartOnDesktop(file, arguments, desktop);
        return Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, WorkingDirectory = Work });
    }

    private static Process StartOnDesktop(string file, string arguments, string desktop)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = desktop };
        ProcessInfo info;
        if (!CreateProcess(file, new StringBuilder("\"" + file + "\" " + arguments), IntPtr.Zero, IntPtr.Zero,
            false, 0x08000000, IntPtr.Zero, Work, ref startup, out info)) throw new Win32Exception();
        try {
            var child = Process.GetProcessById(info.ProcessId);
            if (child.Handle == IntPtr.Zero) throw new Win32Exception();
            return child;
        } finally {
            CloseHandle(info.Thread);
            CloseHandle(info.Process);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCount, YCount, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr ReservedData, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SwitchDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point position);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string file, StringBuilder command, IntPtr processAttrs, IntPtr threadAttrs,
        bool inherit, uint flags, IntPtr env, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
