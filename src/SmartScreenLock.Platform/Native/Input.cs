using System.Runtime.InteropServices;

namespace SmartScreenLock.Platform.Native;

internal static partial class NativeMethods
{
    internal delegate nint Hook(int code, nint message, nint data);
    [DllImport("user32", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static extern nint InstallHook(int kind, Hook callback, nint module, uint threadId);
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")]
    internal static partial nint GetModuleHandle(nint name);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial int UnhookWindowsHookEx(nint handle);
    [LibraryImport("user32")]
    internal static partial nint CallNextHookEx(nint handle, int code, nint message, nint data);
    [LibraryImport("user32")]
    internal static partial short GetAsyncKeyState(int vk);
    internal delegate void DesktopEvent(nint hook, uint eventId, nint hwnd, int objectId, int childId, uint threadId, uint time);
    [DllImport("user32", SetLastError = true)]
    internal static extern nint SetWinEventHook(uint first, uint last, nint module, DesktopEvent callback,
        uint process, uint thread, uint flags);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial int UnhookWinEvent(nint hook);
}
