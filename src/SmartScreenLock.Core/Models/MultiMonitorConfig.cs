using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Core.Models;

public sealed record MultiMonitorConfig
{
    public string DefaultTarget { get; init; } = "AllMonitors";
    public string[] SecondaryMonitorDeviceNames { get; init; } = [];

    public MonitorBounds[] SelectSecondary(IReadOnlyList<MonitorBounds> screens) =>
        screens.Count < 2 || !screens.Any(s => s.IsPrimary) ? [] :
            screens.Where(s => !s.IsPrimary &&
                SecondaryMonitorDeviceNames.Contains(s.DeviceName, StringComparer.OrdinalIgnoreCase)).ToArray();
}
