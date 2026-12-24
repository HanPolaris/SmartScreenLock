using System.Windows.Threading;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.Services;

internal sealed class ScreenService : IScreenService, IDisposable
{
    private readonly IPowerService _power;
    private readonly IInputHookService _input;
    private readonly IOverlayManager _overlay;
    private readonly DispatcherTimer _off = new();
    private bool _active, _hardware;

    public ScreenService(IPowerService power, IInputHookService input, IOverlayManager overlay)
    {
        (_power, _input, _overlay) = (power, input, overlay);
        input.EmergencyEscapeTriggered += overlay.HideSecondary;
        input.NonWakeInputBlocked += Reapply;
        input.HintRequested += overlay.ShowHint;
        _off.Tick += (_, _) =>
        {
            _off.Stop();
            if (!_hardware) return;
            _power.TurnOffMonitorHardware();
        };
    }

    public void Enter(Profile profile, Hotkeys keys)
    {
        _active = true;
        var hybrid = profile.ScreenOffMode == ScreenOffMode.HybridOverlay;
        _hardware = !hybrid || profile.HybridAlsoTurnOffBacklight;
        _input.SetInterceptMode(true);
        if (hybrid) _overlay.Show(keys.WakeKey.Enabled ? keys.WakeKey.ToString() : "任意键");
        if (_hardware) Schedule(hybrid ? 150 : 300);
    }

    private void Reapply()
    {
        // Trailing debounce: wait until stray input settles before issuing a single monitor-off command.
        if (!_hardware) return;
        _off.Stop();
        Schedule(1500);
    }

    private void Schedule(long milliseconds)
    {
        _off.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _off.Start();
    }

    public void Leave(bool wake)
    {
        if (!wake) _overlay.HideSecondary();
        if (!_active) return;
        _off.Stop();
        _hardware = false;
        _input.SetInterceptMode(false);
        _overlay.Hide();
        _active = false;
        if (wake) _power.WakeMonitorHardware();
    }

    public void Dispose()
    {
        _input.EmergencyEscapeTriggered -= _overlay.HideSecondary;
        _input.NonWakeInputBlocked -= Reapply;
        _input.HintRequested -= _overlay.ShowHint;
        Leave(true);
    }
}
