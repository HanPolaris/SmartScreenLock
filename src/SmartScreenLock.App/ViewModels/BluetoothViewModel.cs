using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class DeviceRow(WatchedDevice device) : ObservableObject
{
    public WatchedDevice Device { get; } = device;
    public int Mode { get => (int)Device.DetectionMode; set => Device.DetectionMode = (DetectionMode)value; }
    [ObservableProperty] private string _status = "等待检测";
    [ObservableProperty] private bool? _online;
    [ObservableProperty] private int _strength;

    public void Update(BluetoothDeviceRuntimeState? state)
    {
        Online = state?.Online;
        Strength = state?.Rssi is int value ? Math.Clamp((value + 100) * 2, 0, 100) : 0;
        Status = (Online switch { true => "在线", false => "离线", _ => "等待检测" })
            + (state?.Rssi is int rssi ? $" · {rssi} dBm" : "");
    }
}

public sealed partial class BluetoothViewModel : ObservableObject, IDisposable
{
    private readonly BluetoothLockCoordinator _coordinator;
    private readonly IBluetoothMonitor _monitor;
    private readonly PowerStateMachine _machine;
    private readonly EventLogService _log;
    private readonly CancellationTokenSource _lifetime = new();
    public BluetoothLockConfig Draft { get; private set; }
    public ObservableCollection<DeviceRow> Devices { get; }
    public int Policy { get => (int)Draft.MultiDevicePolicy; set => Draft.MultiDevicePolicy = (MultiDevicePolicy)value; }
    public bool Enabled => _machine.Config.BluetoothLock.Enabled;
    public bool ShowOverlay => Counting && _machine.Config.BluetoothLock.ShowGraceCountdownOverlay && !_machine.IsOff;
    public int Grace => _machine.Config.BluetoothLock.GracePeriodSeconds;
    public string DepartedNames => _coordinator.DepartedNames;
    public event Action? Updated;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _radioStatus = "";
    [ObservableProperty] private bool _radioOn;
    [ObservableProperty] private bool _counting;
    [ObservableProperty] private int _remaining;

    public BluetoothViewModel(BluetoothLockCoordinator coordinator, IBluetoothMonitor monitor,
        PowerStateMachine machine, EventLogService log)
    {
        (_coordinator, _monitor, _machine, _log) = (coordinator, monitor, machine, log);
        Draft = machine.Config.BluetoothLock with { };
        Devices = new(Draft.WatchedDevices.Select(d => new DeviceRow(d with { })));
        _coordinator.Changed += Refresh;
    }

    public void Reset()
    {
        Draft = _machine.Config.BluetoothLock with { };
        Devices.Clear();
        foreach (var device in Draft.WatchedDevices) Devices.Add(new(device with { }));
        OnPropertyChanged(nameof(Draft));
        OnPropertyChanged(nameof(Policy));
    }

    public BluetoothLockConfig Read()
    {
        var current = _machine.Config.BluetoothLock;
        var next = Draft with { Enabled = current.Enabled, WatchedDevices = current.WatchedDevices };
        var edited = Devices.Select(row => row.Device).ToArray();
        if (!current.WatchedDevices.SequenceEqual(edited))
            next.WatchedDevices = edited.Select(d => d with { }).ToArray();
        return current == next ? current : next;
    }

    public async Task ConfigureAsync(CancellationToken ct)
    {
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(Grace));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, ct);
        try { await _coordinator.ApplyAsync(_machine.Config.BluetoothLock, linked.Token); }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            _log.Write("异常", "蓝牙启动", ex.ToString());
            _monitor.Stop();
        }
        if (!linked.IsCancellationRequested) Refresh();
    }

    public void Tick()
    {
        if (!Enabled) return;
        _coordinator.Tick();
        Refresh();
    }

    public void Refresh()
    {
        Remaining = _coordinator.Remaining;
        Counting = _coordinator.State == BluetoothLockState.GraceCountdown;
        RadioOn = Enabled && _monitor.IsLocalRadioEnabled == true && _monitor.Error == null;
        RadioStatus = !Enabled ? "蓝牙监控已关闭" : _monitor.Error != null ? "监听暂停 · " + _monitor.Error :
            _coordinator.State switch
            {
                BluetoothLockState.Starting => "正在检查本机蓝牙…",
                BluetoothLockState.RadioOff => "本机蓝牙已关闭，已暂停防误锁",
                BluetoothLockState.SessionLocked => "系统已锁定，暂停判断",
                BluetoothLockState.Unavailable => "无法读取本机蓝牙状态，已暂停防误锁",
                _ => RadioOn ? "本机蓝牙已开启" : "本机蓝牙已关闭，防误锁保护未启用"
            };
        foreach (var row in Devices)
            row.Update(_coordinator.Devices.FirstOrDefault(d => d.Id == row.Device.Id));
        var total = _machine.Config.BluetoothLock.WatchedDevices.Length;
        Summary = Counting ? $"{Remaining} 秒后锁屏" : !RadioOn ? RadioStatus :
            total == 0 ? "尚未添加信任设备" : $"{_coordinator.Devices.Count(d => d.Online == true)} / {total} 台在线";
        OnPropertyChanged(nameof(DepartedNames));
        Updated?.Invoke();
    }

    [RelayCommand] private void Cancel() => _coordinator.Cancel();
    [RelayCommand] private void Remove(DeviceRow row) => Devices.Remove(row);

    public void SetDiscovery(bool active) => _monitor.SetDiscovery(active && Enabled);
    public IReadOnlyList<BluetoothDeviceInfo> Discover() => _monitor.DiscoverDevices();

    public bool Add(BluetoothDeviceInfo info)
    {
        if (Devices.Any(r => r.Device.Id == info.Id || info.MacAddress.Length > 0 &&
            info.MacAddress.Equals(r.Device.MacAddress, StringComparison.OrdinalIgnoreCase))) return false;
        Devices.Add(new(new(info.Id, info.MacAddress, info.Name)
        {
            DetectionMode = !info.Paired ? DetectionMode.BleRssi :
                info.MacAddress.Length == 0 ? DetectionMode.ConnectionOnly : DetectionMode.Dual
        }));
        return true;
    }

    public void Dispose()
    {
        _coordinator.Changed -= Refresh;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
