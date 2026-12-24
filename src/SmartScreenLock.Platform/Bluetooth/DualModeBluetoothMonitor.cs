using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Platform.Bluetooth;

// All mutable state is owned by the dispatcher. Queued callbacks from retired watchers are ignored.
public sealed class DualModeBluetoothMonitor : IBluetoothMonitor
{
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Connected = "System.Devices.Aep.IsConnected";
    private readonly BluetoothRadioMonitor _radio;
    private readonly IDispatcherService _dispatcher;
    private readonly TimeProvider _clock;
    private readonly EventLogService _log;
    private readonly List<DeviceWatcher> _watchers = [];
    private readonly Dictionary<string, DeviceInformation> _paired = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BleSignal> _signals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Name, int Rssi, long Seen)> _nearby = new();
    private BluetoothLEAdvertisementWatcher? _scanner;
    private BluetoothLockConfig? _config;
    private volatile bool _discovering;
    private volatile HashSet<string> _targets = [];
    private CancellationTokenSource? _startup;
    public event Action? Changed;
    public string? Error { get; private set; }
    public bool? IsLocalRadioEnabled => _radio.IsOn;

    public DualModeBluetoothMonitor(IDispatcherService dispatcher, TimeProvider clock, EventLogService log)
    {
        (_dispatcher, _clock, _log) = (dispatcher, clock, log);
        _radio = new(dispatcher);
        _radio.Changed += RadioChanged;
    }

    public async Task StartAsync(BluetoothLockConfig config, CancellationToken ct)
    {
        Stop();
        if (!config.Enabled) return;
        _config = config;
        _startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _startup.Token;
        try
        {
            await _radio.StartAsync(token);
            token.ThrowIfCancellationRequested();
            RadioChanged();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (_startup?.Token == token) Stop();
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) Fail(ex);
            else _log.Write("蓝牙", "监听已取消", ex.Message);
        }
    }

    private void RadioChanged()
    {
        if (_config == null) return;
        StopWatchers();
        Error = null;
        try
        {
            if (_radio.IsOn == true)
            {
                foreach (var d in _config.WatchedDevices)
                    if (d.DetectionMode != DetectionMode.ConnectionOnly && d.MacAddress.Length > 0)
                        _signals[d.MacAddress] = new(_clock, d.RssiThresholdDbm, d.BleSignalLostSeconds);
                UpdateWatchers();
            }
        }
        catch (Exception ex) { Fail(ex); return; }
        Changed?.Invoke();
    }

    public void SetDiscovery(bool active)
    {
        _discovering = active && _config?.Enabled == true;
        _nearby.Clear();
        if (_config == null || _radio.IsOn != true || Error != null) return;
        try { UpdateWatchers(); }
        catch (Exception ex) { Fail(ex); }
    }

    private void UpdateWatchers()
    {
        bool paired = _discovering || _config!.WatchedDevices.Any(d => d.DetectionMode != DetectionMode.BleRssi);
        if (paired && _watchers.Count == 0)
        {
            Watch(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            Watch(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
        }
        if (!paired) StopPaired();

        _targets = new(_signals.Keys, StringComparer.OrdinalIgnoreCase);
        if (!_discovering && _signals.Count == 0) StopScanner();
        else if (_scanner == null)
        {
            _scanner = new() { ScanningMode = BluetoothLEScanningMode.Passive };
            _scanner.Received += Received;
            _scanner.Stopped += ScannerStopped;
            _scanner.Start();
        }
    }

    private void Watch(string selector)
    {
        var watcher = DeviceInformation.CreateWatcher(selector, [Address, Connected], DeviceInformationKind.AssociationEndpoint);
        _watchers.Add(watcher);
        watcher.Added += Added;
        watcher.Updated += Updated;
        watcher.Removed += Removed;
        watcher.EnumerationCompleted += Completed;
        watcher.Stopped += WatcherStopped;
        watcher.Start();
    }

    private void Post(DeviceWatcher sender, Action update) => _dispatcher.Post(() =>
    {
        if (!_watchers.Contains(sender)) return;
        try { update(); }
        catch (Exception ex) { Fail(ex); return; }
        Changed?.Invoke();
    });

    private void Added(DeviceWatcher sender, DeviceInformation d) => Post(sender, () => _paired[d.Id] = d);
    private void Updated(DeviceWatcher sender, DeviceInformationUpdate update) =>
        Post(sender, () => _paired.GetValueOrDefault(update.Id)?.Update(update));
    private void Removed(DeviceWatcher sender, DeviceInformationUpdate update) =>
        Post(sender, () => _paired.Remove(update.Id));
    private void Completed(DeviceWatcher sender, object args) => Post(sender, () => { });
    private void WatcherStopped(DeviceWatcher sender, object args) =>
        Post(sender, () => throw new InvalidOperationException("蓝牙配对设备监听意外停止"));

    private void Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        var hex = args.BluetoothAddress.ToString("X12");
        var mac = $"{hex[..2]}:{hex[2..4]}:{hex[4..6]}:{hex[6..8]}:{hex[8..10]}:{hex[10..]}";
        if (!_discovering && !_targets.Contains(mac)) return;
        var rssi = args.RawSignalStrengthInDBm;
        var name = args.Advertisement.LocalName;
        _dispatcher.Post(() =>
        {
            if (sender != _scanner) return;
            if (_discovering)
            {
                if (string.IsNullOrWhiteSpace(name)) name = _nearby.GetValueOrDefault(mac).Name ?? "未命名设备";
                _nearby[mac] = (name, rssi, _clock.GetTimestamp());
            }
            if (_signals.TryGetValue(mac, out var signal))
            {
                signal.Observe(rssi);
                Changed?.Invoke();
            }
        });
    }

    private void ScannerStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args) =>
        _dispatcher.Post(() =>
        {
            if (sender == _scanner) Fail(new InvalidOperationException($"BLE 扫描意外停止 · {args.Error}"));
        });

    private static string Mac(DeviceInformation device) =>
        (device.Properties.GetValueOrDefault(Address) as string ?? "").Replace('-', ':').ToUpperInvariant();

    private static bool? IsConnected(DeviceInformation device) =>
        device.Properties.GetValueOrDefault(Connected) as bool?;

    public IReadOnlyList<BluetoothDeviceRuntimeState> GetCurrentStates()
    {
        if (_config == null || Error != null || _radio.IsOn != true) return [];
        var result = new List<BluetoothDeviceRuntimeState>();
        foreach (var device in _config.WatchedDevices)
        {
            bool? connected = null;
            foreach (var endpoint in _paired.Values)
            {
                if (endpoint.Id != device.Id && (device.MacAddress.Length == 0 ||
                    !Mac(endpoint).Equals(device.MacAddress, StringComparison.OrdinalIgnoreCase))) continue;
                connected = IsConnected(endpoint) ?? connected;
                if (connected == true) break;
            }
            if (connected == null && _watchers.Count > 0 &&
                _watchers.All(w => w.Status == DeviceWatcherStatus.EnumerationCompleted)) connected = false;
            var signal = _signals.GetValueOrDefault(device.MacAddress);
            result.Add(new(device.Id, BleSignal.Presence(device.DetectionMode, connected, signal?.Nearby), signal?.Rssi));
        }
        return result;
    }

    public IReadOnlyList<BluetoothDeviceInfo> DiscoverDevices()
    {
        if (!_discovering || _radio.IsOn != true) return [];
        var devices = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in _paired.Values)
        {
            var mac = Mac(d);
            var key = mac.Length == 0 ? d.Id : mac;
            if (devices.GetValueOrDefault(key)?.Connected == true) continue;
            devices[key] = new(d.Id, mac, d.Name, true, IsConnected(d), null);
        }
        foreach (var (mac, info) in _nearby)
        {
            if (_clock.GetElapsedTime(info.Seen).TotalSeconds > 12) continue;
            devices[mac] = devices.TryGetValue(mac, out var paired)
                ? paired with { Rssi = info.Rssi } : new(mac, mac, info.Name, false, null, info.Rssi);
        }
        return devices.Values.OrderBy(d => d.Name).ToArray();
    }

    private void Fail(Exception error)
    {
        Error = error.Message;
        StopWatchers();
        _log.Write("异常", "蓝牙监听", error.ToString());
        Changed?.Invoke();
    }

    private void StopPaired()
    {
        foreach (var w in _watchers)
        {
            w.Added -= Added;
            w.Updated -= Updated;
            w.Removed -= Removed;
            w.EnumerationCompleted -= Completed;
            w.Stopped -= WatcherStopped;
            if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop();
        }
        _watchers.Clear();
        _paired.Clear();
    }

    private void StopScanner()
    {
        if (_scanner == null) return;
        _scanner.Received -= Received;
        _scanner.Stopped -= ScannerStopped;
        if (_scanner.Status == BluetoothLEAdvertisementWatcherStatus.Started) _scanner.Stop();
        _scanner = null;
    }

    private void StopWatchers()
    {
        StopPaired();
        StopScanner();
        _signals.Clear();
        _targets = [];
        _nearby.Clear();
    }

    public void Stop()
    {
        _config = null;
        _discovering = false;
        Error = null;
        var startup = _startup;
        _startup = null;
        startup?.Cancel();
        startup?.Dispose();
        _radio.Dispose();
        StopWatchers();
    }

    public void Dispose() => Stop();
}
