using System.Runtime.InteropServices;
using Microsoft.Win32;
using SmartScreenLock.Core.Interfaces;
using static SmartScreenLock.Platform.Native.NativeMethods;

namespace SmartScreenLock.Platform;

public sealed class DisplayTopologyService : IDisplayService, IDisposable
{
    private readonly IDispatcherService _dispatcher;
    public event Action? Changed;

    public DisplayTopologyService(IDispatcherService dispatcher)
    {
        _dispatcher = dispatcher;
        SystemEvents.DisplaySettingsChanged += SettingsChanged;
    }

    private void SettingsChanged(object? sender, EventArgs args) => _dispatcher.Post(() => Changed?.Invoke());

    public IReadOnlyList<MonitorBounds> Enumerate()
    {
        var screens = new List<MonitorBounds>();
        Check(EnumDisplayMonitors(0, 0, (nint handle, nint _, ref Rect _, nint _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info) == 0) return 0;
            var r = info.Monitor;
            screens.Add(new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, info.Name, (info.Flags & 1) != 0));
            return 1;
        }, 0) != 0);
        if (screens.Count == 0) throw new InvalidOperationException("未找到显示器");
        return screens;
    }

    public void Cover(nint handle, MonitorBounds bounds)
    {
        PreventActivation(handle);
        Check(SetWindowPos(handle, -1, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x50) != 0);
        // WM_DPICHANGED can apply a suggested size during the initial cross-monitor move.
        Check(GetWindowRect(handle, out var actual) != 0);
        if (actual.Left != bounds.X || actual.Top != bounds.Y ||
            actual.Right - actual.Left != bounds.Width || actual.Bottom - actual.Top != bounds.Height)
            Check(SetWindowPos(handle, -1, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x50) != 0);
    }

    public void PreventActivation(nint handle)
    {
        const int exStyle = -20, noActivate = 0x08000000, toolWindow = 0x80;
        SetStyle(handle, exStyle, GetStyle(handle, exStyle) | noActivate | toolWindow);
        Check((GetStyle(handle, exStyle) & noActivate) != 0);
    }

    public void Raise(nint handle) => Check(SetWindowPos(handle, -1, 0, 0, 0, 0, 0x13) != 0);

    public void Dispose() => SystemEvents.DisplaySettingsChanged -= SettingsChanged;
}
