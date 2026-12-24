using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Interfaces;

public interface IInputHookService : IDisposable
{
    void Start(Hotkeys hotkeys);
    void Stop();
    void SetInterceptMode(bool active);
    bool Recording { get; set; }
    event Action? SecondaryMonitorToggleTriggered;
    bool SecondaryToggleEnabled { get; set; }
    event Action? QuickScreenOffTriggered;
    event Action? WakeKeyTriggered;
    event Action? EmergencyEscapeTriggered;
    event Action? NonWakeInputBlocked;
    event Action? HintRequested;
}

public interface IOverlayManager
{
    bool SecondaryActive { get; }
    event Action? SecondaryChanged;
    void ToggleSecondary(MultiMonitorConfig selection);
    void HideSecondary();
    void Show(string wakeKey);
    void Hide();
    void ShowHint();
}

public interface IScreenService
{
    void Enter(Profile profile, Hotkeys keys);
    void Leave(bool wake);
}
