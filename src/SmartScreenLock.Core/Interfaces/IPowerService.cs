namespace SmartScreenLock.Core.Interfaces;

public enum PowerLineStatus { Unknown, Ac, Dc }

public interface IPowerService
{
    PowerLineStatus GetPowerLineStatus();
    int GetBatteryPercent();
    TimeSpan GetSystemIdleTime();
    void SetExecutionState(bool preventDisplayOff, bool preventSystemSleep);
    void ResetExecutionState();
    void TurnOffMonitorHardware();
    void WakeMonitorHardware();
    void LockWorkstation();
    void SuspendSystem(bool hibernate);
    event EventHandler<PowerLineStatus>? PowerLineChanged;
    event EventHandler? SystemResumed;
    event EventHandler<bool>? SessionLockChanged;
}
