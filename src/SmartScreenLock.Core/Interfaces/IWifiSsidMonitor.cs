namespace SmartScreenLock.Core.Interfaces;

public readonly record struct WifiStatus(string? Ssid, string Description);

public interface IWifiSsidMonitor : IDisposable
{
    event Action<WifiStatus>? Changed;
    void Refresh();
}
