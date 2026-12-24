using System.Runtime.InteropServices;

namespace SmartScreenLock.Platform.Native;

internal static partial class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
        public fixed char Device[32];
        public string Name { get { fixed (char* name = Device) return new string(name); } }
    }

    [LibraryImport("user32", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    internal static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("shell32")]
    internal static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("user32")]
    internal static partial nint GetForegroundWindow();
    [LibraryImport("user32")]
    internal static partial int IsIconic(nint window);
    [LibraryImport("user32")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint processId);
    [LibraryImport("user32", EntryPoint = "GetClassNameW")]
    internal static unsafe partial int GetClassName(nint window, char* name, int length);
    [LibraryImport("user32")]
    internal static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32")]
    internal static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("kernel32", SetLastError = true)]
    internal static partial int GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
