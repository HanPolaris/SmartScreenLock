using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Core.StateMachine;

public enum BluetoothLockState { Disabled, Starting, Monitoring, RadioOff, SessionLocked, GraceCountdown, Unavailable }

public sealed class BluetoothLockCoordinator : IDisposable
{
    private readonly IBluetoothMonitor _monitor;
    private readonly PowerStateMachine _power;
    private readonly TimeProvider _clock;
    private readonly EventLogService _log;
    private readonly Dictionary<string, bool> _previous = [];
    private readonly Dictionary<string, long> _departed = [];
    private BluetoothLockConfig _config = new();
    private long _started;
    private bool _ready;
    private int _generation;

    public BluetoothLockState State { get; private set; }
    public IReadOnlyList<BluetoothDeviceRuntimeState> Devices { get; private set; } = [];
    public string DepartedNames => string.Join("、", _config.WatchedDevices.Where(d => _departed.ContainsKey(d.Id)).Select(d => d.Name));
    public int Remaining => State != BluetoothLockState.GraceCountdown ? 0 :
        Math.Max(0, _config.GracePeriodSeconds - (int)_clock.GetElapsedTime(_started).TotalSeconds);
    public event Action? Changed;

    public BluetoothLockCoordinator(IBluetoothMonitor monitor, PowerStateMachine power, TimeProvider clock, EventLogService log)
    {
        (_monitor, _power, _clock, _log) = (monitor, power, clock, log);
        _power.Changed += PowerChanged;
    }

    public async Task ApplyAsync(BluetoothLockConfig config, CancellationToken ct)
    {
        int generation = ++_generation;
        _ready = false;
        _monitor.Changed -= Evaluate;
        _monitor.Stop();
        _config = config;
        Pause(config.Enabled ? BluetoothLockState.Starting : BluetoothLockState.Disabled);
        if (!config.Enabled) return;

        await _monitor.StartAsync(config, ct);
        if (generation != _generation || ct.IsCancellationRequested) return;
        _ready = true;
        _monitor.Changed += Evaluate;
        Evaluate();
    }

    private void PowerChanged(PowerState state, string reason)
    {
        if (!_ready) return;
        if (state is PowerState.Locked or PowerState.Sleeping) Pause(BluetoothLockState.SessionLocked);
        else if (State == BluetoothLockState.SessionLocked) Evaluate();
    }

    private void Pause(BluetoothLockState state)
    {
        _previous.Clear();
        _departed.Clear();
        Devices = [];
        Transition(state);
    }

    private void Transition(BluetoothLockState next)
    {
        if (State == next) return;
        if (next == BluetoothLockState.GraceCountdown)
        {
            if (_config.MultiDevicePolicy == MultiDevicePolicy.AllDisconnected)
                _started = _clock.GetTimestamp();
            _log.Write("蓝牙", "设备离开", $"{DepartedNames} · {_config.GracePeriodSeconds} 秒后锁屏");
        }
        else _log.Write("蓝牙", "监控状态", next.ToString());
        State = next;
        Changed?.Invoke();
    }

    private void Evaluate()
    {
        if (!_ready || !_config.Enabled) return;
        if (_power.State is PowerState.Locked or PowerState.Sleeping)
        {
            Pause(BluetoothLockState.SessionLocked);
            return;
        }
        var radio = _monitor.IsLocalRadioEnabled;
        if (radio == null || _monitor.Error != null)
        {
            Pause(BluetoothLockState.Unavailable);
            return;
        }
        if (!radio.Value && _config.PauseWhenLocalRadioOff)
        {
            Pause(BluetoothLockState.RadioOff);
            return;
        }

        Devices = radio.Value ? _monitor.GetCurrentStates() :
            _config.WatchedDevices.Select(d => new BluetoothDeviceRuntimeState(d.Id, false)).ToArray();
        bool reconnected = false;
        foreach (var device in Devices)
        {
            if (device.Online is not bool online) continue;
            if (!_previous.TryGetValue(device.Id, out var wasOnline))
            {
                // A first observation during discovery is not a reconnection.
                if (online) _previous[device.Id] = true;
                continue;
            }
            if (online != wasOnline)
            {
                if (online)
                {
                    reconnected = true;
                    _departed.Remove(device.Id);
                }
                else _departed[device.Id] = _clock.GetTimestamp();
            }
            _previous[device.Id] = online;
        }

        // Only an observed online -> offline edge arms a lock. Initial enumeration cannot lock the PC.
        bool trigger;
        if (_config.MultiDevicePolicy == MultiDevicePolicy.AllDisconnected)
            trigger = _departed.Count > 0 && Devices.Count == _config.WatchedDevices.Length &&
                Devices.All(d => d.Online == false);
        else
        {
            // Each outstanding departure must receive its own full grace period.
            var earliest = Devices.Where(d => d.Online == false && _departed.ContainsKey(d.Id))
                .Min(d => (long?)_departed[d.Id]);
            trigger = earliest.HasValue;
            if (trigger) _started = earliest.GetValueOrDefault();
        }
        Transition(trigger ? BluetoothLockState.GraceCountdown : BluetoothLockState.Monitoring);
        if (reconnected && _config.WakeScreenOnReconnectIfNotLocked && _power.IsOff)
            _power.WakeOnReconnect();
    }

    public void Tick()
    {
        if (!_ready) return;
        Evaluate();
        if (State != BluetoothLockState.GraceCountdown || Remaining > 0) return;

        // Recheck the live radio at the deadline, independently of queued DeviceWatcher events.
        if (_monitor.Error != null || _monitor.IsLocalRadioEnabled == null ||
            _config.PauseWhenLocalRadioOff && _monitor.IsLocalRadioEnabled != true)
        {
            Evaluate();
            return;
        }
        _departed.Clear();
        try { _power.LockOnDeparture(); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _log.Write("异常", "蓝牙锁屏", ex.ToString());
            Transition(BluetoothLockState.Monitoring);
        }
    }

    public void Cancel()
    {
        if (State != BluetoothLockState.GraceCountdown) return;
        _departed.Clear();
        _log.Write("蓝牙", "取消本次锁屏", "等待设备重连");
        Transition(BluetoothLockState.Monitoring);
    }

    public void Dispose()
    {
        _generation++;
        _ready = false;
        _power.Changed -= PowerChanged;
        _monitor.Changed -= Evaluate;
        _monitor.Stop();
    }
}
