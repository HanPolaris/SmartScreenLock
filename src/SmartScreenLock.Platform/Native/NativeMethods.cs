using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SmartScreenLock.Platform.Native;

internal static partial class NativeMethods
{
    internal struct LastInput { public uint Size, Tick; }
    internal struct PowerStatus
    {
        public byte Line, Flags, Percent, Saver;
        public uint Remaining, Full;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeybdInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HardwareInput
    {
        public uint Msg;
        public ushort ParamL, ParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeybdInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct InputRecord
    {
        public uint Type;
        public InputUnion Data;
    }

    internal static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [LibraryImport("user32", SetLastError = true)]
    internal static partial int GetLastInputInfo(ref LastInput input);
    [LibraryImport("kernel32", SetLastError = true)]
    internal static partial int GetSystemPowerStatus(out PowerStatus status);
    [LibraryImport("kernel32")]
    internal static partial uint SetThreadExecutionState(uint flags);
    [LibraryImport("user32", EntryPoint = "PostMessageW", SetLastError = true)]
    internal static partial int PostMessage(nint hwnd, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial uint SendInput(uint count, ref InputRecord input, int size);
    [LibraryImport("user32", SetLastError = true)]
    internal static partial int LockWorkStation();
    [LibraryImport("powrprof", SetLastError = true)]
    internal static partial byte SetSuspendState(byte hibernate, byte force, byte disableWake);
}
