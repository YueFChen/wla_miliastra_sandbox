using System.Runtime.InteropServices;
using System.Text;

namespace Sandbox.Application;

internal static class DetachedProcess
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb; public string? reserved, desktop, title; public int x, y, xSize, ySize, xChars, yChars, fill, flags; public short show, reserved2; public IntPtr reservedPtr, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public IntPtr process, thread; public int pid, tid;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Security
    {
        public int length; public IntPtr descriptor; [MarshalAs(UnmanagedType.Bool)] public bool inherit;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string name, uint access, uint share, ref Security security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string application, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string? directory, ref StartupInfo startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    // Windows argument quoting, with executable passed separately to CreateProcess.
    static string Quote(string s)
    {
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in s)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            b.Append(c);
            slashes = 0;
        }
        b.Append('\\', slashes * 2);
        b.Append('"');
        return b.ToString();
    }
    internal static System.Diagnostics.Process Start(string executable, params string[] args)
    {
        {
            var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
            var command = new StringBuilder(string.Join(" ", new[] { executable }.Concat(args).Select(Quote)));
            if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, Path.GetDirectoryName(executable), ref startup, out var p))
                throw new BridgeException("LAUNCH_FAILED", "无法启动宿主，Win32 " + Marshal.GetLastWin32Error());
            try
            {
                return System.Diagnostics.Process.GetProcessById(p.pid);
            }
            finally { CloseHandle(p.thread); CloseHandle(p.process); }
        }
    }
}
