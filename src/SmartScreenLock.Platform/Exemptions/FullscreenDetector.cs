using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static SmartScreenLock.Platform.Native.NativeMethods;

namespace SmartScreenLock.Platform.Exemptions;

public sealed class FullscreenDetector
{
    public unsafe string? Detect()
    {
        var hwnd = GetForegroundWindow();
        var presentation = SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;
        if (hwnd == 0 || IsIconic(hwnd) != 0) return presentation ? "演示模式" : null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == Environment.ProcessId) return null;
        char* buffer = stackalloc char[256];
        var name = new string(buffer, 0, GetClassName(hwnd, buffer, 256));
        if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "CabinetWClass" or "ExploreWClass") return null;
        if (!presentation)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetWindowRect(hwnd, out var r) == 0 || GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info) == 0)
                return null;
            var m = info.Monitor;
            if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return null;
        }
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception)
        {
            return null; // The foreground process exited or is protected.
        }
    }
}
