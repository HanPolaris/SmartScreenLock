using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;
using SmartScreenLock.Platform.Input;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly PowerStateMachine _machine;
    private readonly ConfigService _store;
    private readonly EventLogService _log;
    private readonly IPowerService _power;
    private readonly IExemptionEvaluator _evaluator;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _sampling;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(500) };
    public ExemptionsViewModel Exemptions { get; }
    public MultiMonitorViewModel Monitors { get; }
    [ObservableProperty] private string _exemptionMessage = "";
    public BluetoothViewModel Bluetooth { get; }
    public bool BluetoothEnabled
    {
        get => Bluetooth.Enabled;
        set { if (value != Bluetooth.Enabled) ToggleBluetooth(); }
    }
    public IInputHookService Input { get; }
    public AppConfig Config => _machine.Config;
    public IEnumerable<LogEntry> Recent => _log.Recent;
    public string PolicyAction => Config.Enabled ? "暂停托管" : "恢复托管";
    public bool CanSwitch => !Coffee;
    public bool Coffee => _machine.State == PowerState.KeepAwake;
    public event Action? Updated;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _countdown = "";
    [ObservableProperty] private string _supply = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private PolicyEditor _ac = null!;
    [ObservableProperty] private PolicyEditor _dc = null!;
    public bool Hardware { get => !Hybrid; set => Hybrid = !value; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Hardware))] private bool _hybrid;
    [ObservableProperty] private bool _backlight;
    [ObservableProperty] private HotkeyBinding _quick = null!;
    [ObservableProperty] private HotkeyBinding _wake = null!;
    [ObservableProperty] private HotkeyBinding _secondary = null!;
    [ObservableProperty] private bool _wakeEnabled;
    [ObservableProperty] private bool _inherit;
    [ObservableProperty] private int _coffeeIndex;
    public string? HotkeyError => CheckHotkeys(Quick, Wake, Secondary);

    private static string? CheckHotkeys(params HotkeyBinding[] bindings)
    {
        var keys = bindings.Select(LowLevelInputHookService.Resolve).ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].Validate() is string error) return error;
            if (keys.Take(i).Any(keys[i].ConflictsWith)) return "快捷键重复或触发方式冲突，请重新录制";
        }
        return null;
    }

    public MainViewModel(PowerStateMachine machine, ConfigService store, EventLogService log,
        IPowerService power, IInputHookService input, BluetoothViewModel bluetooth, IExemptionEvaluator evaluator,
        ExemptionsViewModel exemptions, MultiMonitorViewModel monitors, IWifiSsidMonitor wifi, TimeProvider clock,
        IStartupService startup, IDispatcherService dispatcher)
    {
        (_machine, _store, _log, _power, Input) = (machine, store, log, power, input);
        Exemptions = exemptions;
        Monitors = monitors;
        Bluetooth = bluetooth;
        _evaluator = evaluator;
        _startup = startup;
        Logs = new(log, dispatcher);
        _defaultId = Config.ActiveProfileId;
        TargetId = _defaultId;
        _clock = clock;
        _wifi = wifi;
        _wifi.Changed += WifiChanged;
        _machine.Changed += OnTransition;
        _tick.Tick += async (_, _) =>
        {
            EvaluateProfile();
            Bluetooth.Tick();
            await TickPowerAsync(_lifetime.Token);
        };
        _delay.Tick += (_, _) => { _delay.Stop(); _machine.QuickOff(); };
        ResetEditors();
        _machine.Apply(Config);
        _ = Bluetooth.ConfigureAsync(CancellationToken.None);
        EvaluateProfile();
        if (WifiEnabled) _wifi.Refresh();
        _tick.Start();
    }

    private async Task TickPowerAsync(CancellationToken ct)
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var config = Config;
            if (config.Enabled && _machine.State != PowerState.Sleeping)
            {
                var result = await _evaluator.EvaluateAsync(config.ActiveProfile.Exemptions, ct);
                if (ct.IsCancellationRequested || config != Config) return;
                if (_machine.Exemption.Level != result.Level)
                {
                    _log.Write("豁免", config.ActiveProfile.Name, result.BlocksSleep ? result.Reason : "豁免结束");
                    OnPropertyChanged(nameof(Recent));
                }
                _machine.SetExemption(result);
            }
            _machine.Tick();
            Refresh();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { _sampling = false; }
    }

    private void ResetEditors()
    {
        Exemptions.Reset(Config.ActiveProfile.Exemptions);
        Monitors.Reset();
        Ac = new(Config.ActiveProfile.AcPolicy);
        Dc = new(Config.ActiveProfile.DcPolicy);
        Hybrid = Config.ActiveProfile.ScreenOffMode == ScreenOffMode.HybridOverlay;
        Backlight = Config.ActiveProfile.HybridAlsoTurnOffBacklight;
        Quick = Config.Hotkeys.QuickScreenOff;
        Wake = Config.Hotkeys.WakeKey;
        WakeEnabled = Wake.Enabled;
        Secondary = Config.Hotkeys.SecondaryMonitorToggle;
        Inherit = Config.Hotkeys.QuickScreenOffInheritsDelayedLock;
    }

    partial void OnQuickChanged(HotkeyBinding value) => OnPropertyChanged(nameof(HotkeyError));
    partial void OnWakeChanged(HotkeyBinding value) => OnPropertyChanged(nameof(HotkeyError));
    partial void OnSecondaryChanged(HotkeyBinding value) => OnPropertyChanged(nameof(HotkeyError));

    [RelayCommand]
    private void Apply()
    {
        if (HotkeyError is string error) { Message = error; return; }
        var ac = Ac.Read();
        var dc = Dc.Read();
        if (ac.Validate() is string a) { Message = "接通电源 · " + a; return; }
        if (dc.Validate() is string d) { Message = "使用电池 · " + d; return; }
        var profile = Config.ActiveProfile with
        {
            Exemptions = Exemptions.Read(), PrivacyActions = Monitors.Privacy with { },
            AcPolicy = ac, DcPolicy = dc, HybridAlsoTurnOffBacklight = Backlight,
            ScreenOffMode = Hybrid ? ScreenOffMode.HybridOverlay : ScreenOffMode.Hardware
        };
        Save(Config with
        {
            MultiMonitor = Monitors.Read(),
            BluetoothLock = Bluetooth.Read(),
            Profiles = Config.Profiles.Select(p => p.Id == ProfileId ? profile : p).ToArray(),
            Hotkeys = new Hotkeys { QuickScreenOff = Quick, WakeKey = Wake with { Enabled = WakeEnabled },
                SecondaryMonitorToggle = Secondary, QuickScreenOffInheritsDelayedLock = Inherit }
        });
    }

    private bool Save(AppConfig next)
    {
        try { _store.Save(next with { ActiveProfileId = _defaultId }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Message = "无法保存 · " + ex.Message;
            _log.Write("异常", "配置", ex.Message);
            OnPropertyChanged(nameof(ProfileId));
            return false;
        }
        bool bluetoothChanged = next.BluetoothLock != Config.BluetoothLock;
        var choicesChanged = !next.Profiles.Select(p => (p.Id, p.Name)).SequenceEqual(Config.Profiles.Select(p => (p.Id, p.Name)));
        _machine.Apply(next);
        if (choicesChanged) RefreshChoices();
        if (bluetoothChanged)
        {
            Bluetooth.Reset();
            _ = Bluetooth.ConfigureAsync(CancellationToken.None);
            OnPropertyChanged(nameof(BluetoothEnabled));
        }
        ResetEditors();
        OnPropertyChanged(nameof(Config));
        OnPropertyChanged(nameof(PolicyAction));
        OnPropertyChanged(nameof(ProfileId));
        Message = "已保存并应用 · " + next.ActiveProfile.Name;
        EvaluateProfile();
        return true;
    }

    [RelayCommand]
    private void ToggleBluetooth()
    {
        var next = Config.BluetoothLock with { Enabled = !Bluetooth.Enabled };
        try
        {
            _store.Save(Config with { ActiveProfileId = _defaultId, BluetoothLock = next });
            Message = next.Enabled ? "蓝牙离开锁屏已开启" : "蓝牙离开锁屏已关闭";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Write("异常", "保存蓝牙开关", ex.Message);
            Message = "蓝牙开关未能保存 · " + ex.Message;
            if (next.Enabled) { OnPropertyChanged(nameof(BluetoothEnabled)); return; }
        }
        Config.BluetoothLock = next;
        _ = Bluetooth.ConfigureAsync(CancellationToken.None);
        OnPropertyChanged(nameof(BluetoothEnabled));
        Updated?.Invoke();
    }

    [RelayCommand] private void TogglePolicy() => Save(Config with { Enabled = !Config.Enabled });
    [RelayCommand] private void QuickOff() => _delay.Start();
    [RelayCommand] private void ToggleCoffee() => SetCoffee(Coffee ? 0 : new[] { 30, 60, 120, -1 }[CoffeeIndex]);
    public void SetCoffee(int minutes)
    {
        _machine.KeepAwake(minutes < 0 ? null : TimeSpan.FromMinutes(minutes));
        EvaluateProfile();
    }

    private void OnTransition(PowerState state, string reason)
    {
        Monitors.ToggleCommand.NotifyCanExecuteChanged();
        if (Bluetooth.Enabled) Bluetooth.Refresh();
        _log.Write(state.ToString(), Config.ActiveProfile.Name, reason);
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(Coffee));
        OnPropertyChanged(nameof(CanSwitch));
        Refresh();
    }

    private static string Time(double seconds)
    {
        var whole = (int)Math.Max(0, Math.Ceiling(seconds));
        return $"{whole / 60:00}:{whole % 60:00}";
    }

    private void Refresh()
    {
        int battery = _power.GetBatteryPercent();
        Supply = (_machine.Line switch
        {
            PowerLineStatus.Ac => "接通电源 AC", PowerLineStatus.Dc => "使用电池 DC", _ => "电源未知"
        }) + (battery >= 0 ? $"   ·   {battery}%" : "");
        Status = !Config.Enabled ? "已暂停" : _machine.State switch
        {
            PowerState.Active => "运行中", PowerState.KeepAwake => "咖啡模式",
            PowerState.Locked => "已锁屏", PowerState.Sleeping => "准备睡眠", _ => "息屏中"
        };
        var exemption = _machine.Exemption;
        ExemptionMessage = !Config.Enabled || !exemption.BlocksSleep ? "" :
            (exemption.BlocksScreen ? "防打扰 · " : "仅暂停睡眠与休眠 · ") + exemption.Reason;
        var policy = _machine.Policy;
        double left = policy.IdleScreenOffSeconds - _machine.Idle.TotalSeconds;
        Countdown = !Config.Enabled ? "由 Windows 管理" : Coffee ?
            (_machine.CoffeeRemaining is { } t ? "常亮剩余 " + Time(t.TotalSeconds) : "常亮至手动关闭") :
            _machine.State != PowerState.Active ? Status :
            exemption.BlocksScreen ? "自动息屏已暂停" :
            !policy.EnableIdleScreenOff ? "从不自动息屏" : "距离息屏 " + Time(left);
        Progress = Config.Enabled && !exemption.BlocksScreen && policy.EnableIdleScreenOff && _machine.State == PowerState.Active
            ? Math.Clamp(left / policy.IdleScreenOffSeconds, 0, 1) : 0;
        if (_log.WriteError is string error) Message = "日志写入失败 · " + error;
        Updated?.Invoke();
    }

    public void Dispose()
    {
        Logs.Stop();
        _wifi.Changed -= WifiChanged;
        _tick.Stop();
        _lifetime.Cancel();
        _lifetime.Dispose();
        _delay.Stop();
        _machine.Changed -= OnTransition;
    }
}
