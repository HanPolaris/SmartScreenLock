using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Interfaces;

public interface IBluetoothMonitor : IDisposable
{
    event Action? Changed;
    bool? IsLocalRadioEnabled { get; }
    string? Error { get; }
    Task StartAsync(BluetoothLockConfig config, CancellationToken ct);
    void Stop();
    IReadOnlyList<BluetoothDeviceRuntimeState> GetCurrentStates();
    void SetDiscovery(bool active);
    IReadOnlyList<BluetoothDeviceInfo> DiscoverDevices();
}
