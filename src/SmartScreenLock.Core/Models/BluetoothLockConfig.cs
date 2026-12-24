namespace SmartScreenLock.Core.Models;

public enum MultiDevicePolicy { AllDisconnected, AnyDisconnected }
public enum DetectionMode { Dual, ConnectionOnly, BleRssi }

public sealed record BluetoothLockConfig
{
    public bool Enabled { get; set; }
    public MultiDevicePolicy MultiDevicePolicy { get; set; }
    public int GracePeriodSeconds { get; set; } = 15;
    public bool PauseWhenLocalRadioOff { get; set; } = true;
    public bool WakeScreenOnReconnectIfNotLocked { get; set; } = true;
    public bool ShowGraceCountdownOverlay { get; set; } = true;
    public WatchedDevice[] WatchedDevices { get; set; } = [];

    public void Validate()
    {
        if (GracePeriodSeconds is < 5 or > 120 || WatchedDevices == null)
            throw new InvalidDataException("蓝牙宽限时间应为 5 至 120 秒，设备列表不能为空值");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in WatchedDevices)
            if (d == null || string.IsNullOrWhiteSpace(d.Id) || !ids.Add(d.Id) ||
                !string.IsNullOrEmpty(d.MacAddress) && !addresses.Add(d.MacAddress) ||
                d.RssiThresholdDbm is < -95 or > -50 || d.BleSignalLostSeconds < 1)
                throw new InvalidDataException("蓝牙设备重复、标识为空或信号参数超出范围");
    }
}

public sealed record WatchedDevice(string Id, string MacAddress, string Name)
{
    public DetectionMode DetectionMode { get; set; }
    public int RssiThresholdDbm { get; set; } = -82;
    public int BleSignalLostSeconds { get; set; } = 12;
}

public sealed record BluetoothDeviceInfo(string Id, string MacAddress, string Name,
    bool Paired, bool? Connected, int? Rssi);

public sealed record BluetoothDeviceRuntimeState(string Id, bool? Online, int? Rssi = null);
