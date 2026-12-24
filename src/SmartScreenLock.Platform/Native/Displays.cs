using System.Runtime.InteropServices;

namespace SmartScreenLock.Platform.Native;

internal static partial class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }
    internal delegate int MonitorCallback(nint monitor, nint dc, ref Rect bounds, nint data);
    [DllImport("user32", SetLastError = true)]
    internal static extern int EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [LibraryImport("user32", EntryPoint = "GetWindowLongW")]
    internal static partial int GetStyle(nint window, int index);
    [LibraryImport("user32", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static partial int SetStyle(nint window, int index, int style);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
