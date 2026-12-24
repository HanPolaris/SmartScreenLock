using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
using SmartScreenLock.Core.Interfaces;
using static SmartScreenLock.Platform.Native.NativeMethods;

namespace SmartScreenLock.Platform.Power;

public sealed class PowerService : IPowerService, IDisposable
{
    private readonly IDispatcherService _dispatcher;
    // A hidden top-level window receives broadcasts. HWND_MESSAGE would miss them.
    private readonly HwndSource _source = new(new HwndSourceParameters("SmartScreenLock.Power")
        { WindowStyle = 0, Width = 0, Height = 0 });
    private long _lastReset = Environment.TickCount64;
    private bool _disposed;

    public event EventHandler<PowerLineStatus>? PowerLineChanged;
    public event EventHandler? SystemResumed;
    public event EventHandler<bool>? SessionLockChanged;

    public PowerService(IDispatcherService dispatcher)
    {
        _dispatcher = dispatcher;
        _source.AddHook(WindowProc);
        SystemEvents.SessionSwitch += SessionChanged;
    }

    private nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x218)
        {
            if (wParam == 0xA) _dispatcher.Post(() => PowerLineChanged?.Invoke(this, GetPowerLineStatus()));
            if (wParam is 0x12 or 7) _dispatcher.Post(() =>
            {
                _lastReset = Environment.TickCount64;
                SystemResumed?.Invoke(this, EventArgs.Empty);
            });
        }
        return 0;
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        _dispatcher.Post(() =>
        {
            var locked = args.Reason == SessionSwitchReason.SessionLock;
            if (!locked) _lastReset = Environment.TickCount64;
            SessionLockChanged?.Invoke(this, locked);
        });
    }

    private static PowerStatus Status()
    {
        Check(GetSystemPowerStatus(out var status) != 0);
        return status;
    }

    public PowerLineStatus GetPowerLineStatus() => Status().Line switch
    {
        0 => PowerLineStatus.Dc, 1 => PowerLineStatus.Ac, _ => PowerLineStatus.Unknown
    };

    public int GetBatteryPercent() => Status().Percent is <= 100 and var value ? value : -1;

    public TimeSpan GetSystemIdleTime()
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        Check(GetLastInputInfo(ref input) != 0);
        var idle = unchecked((uint)Environment.TickCount - input.Tick);
        return TimeSpan.FromMilliseconds(Math.Min(idle, Environment.TickCount64 - _lastReset));
    }

    private void Execute(uint flags)
    {
        _source.Dispatcher.VerifyAccess();
        if (SetThreadExecutionState(flags) == 0)
            throw new InvalidOperationException("Windows 拒绝电源托管请求");
    }

    public void SetExecutionState(bool preventDisplayOff, bool preventSystemSleep) =>
        Execute(0x80000000u | (preventDisplayOff ? 2u : 0) | (preventSystemSleep ? 1u : 0));

    public void ResetExecutionState() => Execute(0x80000000);
    public void TurnOffMonitorHardware() => Check(PostMessage(_source.Handle, 0x112, 0xf170, 2) != 0);

    public void WakeMonitorHardware()
    {
        // Restore display-required state + send a 0-delta mouse pulse for instant Windows 10/11 Modern Standby wake.
        Execute(0x80000000u | 2u | 1u);
        var wakePulse = new InputRecord
        {
            Type = 0, // INPUT_MOUSE
            Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0001 } } // MOUSEEVENTF_MOVE (dx=0, dy=0)
        };
        _ = SendInput(1, ref wakePulse, Marshal.SizeOf<InputRecord>());
        Check(PostMessage(_source.Handle, 0x112, 0xf170, -1) != 0);
    }

    public void LockWorkstation() => Check(LockWorkStation() != 0);

    public void SuspendSystem(bool hibernate)
    {
        ResetExecutionState();
        Check(SetSuspendState(hibernate ? (byte)1 : (byte)0, 0, 0) != 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.SessionSwitch -= SessionChanged;
        _source.RemoveHook(WindowProc);
        try { ResetExecutionState(); }
        finally { _source.Dispose(); }
    }
}
