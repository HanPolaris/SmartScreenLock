using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Core.StateMachine;

public enum PowerState { Active, KeepAwake, ScreenOffAuto, ScreenOffManual, Locked, Sleeping }

public sealed class PowerStateMachine : IDisposable
{
    private readonly IPowerService _power;
    private readonly IScreenService _screen;
    private readonly IInputHookService _input;
    private readonly TimeProvider _clock;
    private readonly PrivacyController? _privacy;
    private long _reset, _offAt, _coffeeAt, _renewed;
    private TimeSpan? _coffee;
    private bool _disposed;

    public ExemptionEvaluationResult Exemption { get; private set; } = ExemptionEvaluationResult.None;
    public PowerState State { get; private set; }
    public AppConfig Config { get; private set; }
    public PowerLineStatus Line { get; private set; }
    public PowerPolicy Policy => Line == PowerLineStatus.Dc ? Config.ActiveProfile.DcPolicy : Config.ActiveProfile.AcPolicy;
    public bool IsOff => State is PowerState.ScreenOffAuto or PowerState.ScreenOffManual;
    public TimeSpan Idle { get; private set; }
    public TimeSpan? CoffeeRemaining => _coffee - _clock.GetElapsedTime(_coffeeAt);
    public event Action<PowerState, string>? Changed;

    public PowerStateMachine(IPowerService power, IScreenService screen, IInputHookService input,
        TimeProvider clock, AppConfig config, PrivacyController? privacy = null)
    {
        (_power, _screen, _input, _clock, Config) = (power, screen, input, clock, config);
        _privacy = privacy;
        power.PowerLineChanged += LineChanged;
        power.SessionLockChanged += SessionChanged;
        power.SystemResumed += Resumed;
        input.QuickScreenOffTriggered += QuickOff;
        input.WakeKeyTriggered += Wake;
        input.EmergencyEscapeTriggered += Escape;
    }

    public void Apply(AppConfig config)
    {
        Config = config;
        Exemption = ExemptionEvaluationResult.None;
        Line = _power.GetPowerLineStatus();
        if (State == PowerState.KeepAwake && config.Enabled)
        {
            _input.Start(config.Hotkeys);
            Renew();
        }
        else if (State is PowerState.Locked or PowerState.Sleeping) Renew();
        else Activate("应用策略", IsOff);
    }

    private void LineChanged(object? sender, PowerLineStatus line)
    {
        Line = line;
        Tick();
    }

    private void SessionChanged(object? sender, bool locked)
    {
        if (!locked) Activate("解锁", false);
        else if (State is not (PowerState.Locked or PowerState.Sleeping))
        {
            if (!IsOff) _offAt = _clock.GetTimestamp();
            Lock(request: false);
        }
    }

    private void Resumed(object? sender, EventArgs args) => Activate("从睡眠恢复", false);
    private void Wake() { if (IsOff) Activate("按键唤醒", true); }
    private void Escape() { if (IsOff) Activate("紧急退出", true, emergency: true); }

    private void Activate(string reason, bool wake, bool emergency = false)
    {
        _privacy?.Leave(emergency);
        if (IsOff) _screen.Leave(wake);
        _reset = _clock.GetTimestamp();
        Idle = TimeSpan.Zero;
        _coffee = null;
        if (Config.Enabled) _input.Start(Config.Hotkeys);
        else _input.Stop();
        Transition(PowerState.Active, reason);
    }

    public void KeepAwake(TimeSpan? duration)
    {
        if (!Config.Enabled || State is not (PowerState.Active or PowerState.KeepAwake)) return;
        if (duration == TimeSpan.Zero) { Activate("关闭咖啡模式", false); return; }
        _coffee = duration;
        _coffeeAt = _clock.GetTimestamp();
        Transition(PowerState.KeepAwake, "临时常亮");
    }

    public void QuickOff()
    {
        if (Config.Enabled && State is PowerState.Active or PowerState.KeepAwake) Enter(true);
    }

    private void Enter(bool manual)
    {
        _offAt = _clock.GetTimestamp();
        Transition(manual ? PowerState.ScreenOffManual : PowerState.ScreenOffAuto,
            manual ? "快捷息屏" : "无活动超时");
        _privacy?.Enter(Config.ActiveProfile.PrivacyActions, manual);
        _screen.Enter(Config.ActiveProfile, Config.Hotkeys);
    }

    public void WakeOnReconnect()
    {
        if (IsOff) Activate("蓝牙设备重连", true);
    }

    public void LockOnDeparture()
    {
        if (State is PowerState.Locked or PowerState.Sleeping) return;
        if (!IsOff) _offAt = _clock.GetTimestamp();
        Lock(request: true, "蓝牙离开宽限期结束");
    }

    private void Lock(bool request, string reason = "延迟锁屏")
    {
        _input.Stop();
        _screen.Leave(false);
        Transition(PowerState.Locked, request ? reason : "系统锁屏");
        if (!request) return;
        try { _power.LockWorkstation(); }
        catch
        {
            Activate("锁屏请求失败", false);
            throw;
        }
    }

    public void SetExemption(ExemptionEvaluationResult result) => Exemption = result;

    public void Tick()
    {
        if (!Config.Enabled || State == PowerState.Sleeping || _disposed) return;
        if (_clock.GetElapsedTime(_renewed) >= TimeSpan.FromSeconds(30)) Renew();
        var policy = Policy;
        if (State == PowerState.KeepAwake)
        {
            if (CoffeeRemaining <= TimeSpan.Zero) Activate("咖啡模式到期", false);
            return;
        }
        if (State == PowerState.Active)
        {
            if (Exemption.BlocksScreen)
            {
                _reset = _clock.GetTimestamp();
                Idle = TimeSpan.Zero;
                return;
            }
            Idle = TimeSpan.FromTicks(Math.Min(_power.GetSystemIdleTime().Ticks, _clock.GetElapsedTime(_reset).Ticks));
            if (!_input.Recording && policy.EnableIdleScreenOff && Idle.TotalSeconds >= policy.IdleScreenOffSeconds)
                Enter(false);
            return;
        }
        if (State == PowerState.ScreenOffManual && !Config.Hotkeys.QuickScreenOffInheritsDelayedLock) return;

        // Both deadlines refer to the original screen-off time, including across AC/DC switches.
        var elapsed = _clock.GetElapsedTime(_offAt).TotalSeconds;
        if (!Exemption.BlocksScreen && IsOff && policy.EnableDelayedLock && elapsed >= policy.DelayedLockAfterScreenOffSeconds)
            Lock(request: true);
        if (!Exemption.BlocksSleep && policy.EnableDelayedPowerAction && elapsed >= policy.DelayedPowerActionAfterScreenOffSeconds)
        {
            _input.Stop();
            _screen.Leave(false);
            Transition(PowerState.Sleeping, policy.PowerActionType.ToString());
            _power.SuspendSystem(policy.PowerActionType == PowerActionType.Hibernate);
        }
    }

    private void Transition(PowerState state, string reason)
    {
        State = state;
        Renew();
        Changed?.Invoke(state, reason);
    }

    private void Renew()
    {
        _renewed = _clock.GetTimestamp();
        if (!Config.Enabled || State == PowerState.Sleeping) _power.ResetExecutionState();
        else
        {
            var profile = Config.ActiveProfile;
            bool soft = profile.ScreenOffMode == ScreenOffMode.HybridOverlay && !profile.HybridAlsoTurnOffBacklight;
            _power.SetExecutionState(State is PowerState.Active or PowerState.KeepAwake || IsOff && soft, true);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _power.PowerLineChanged -= LineChanged;
        _power.SessionLockChanged -= SessionChanged;
        _power.SystemResumed -= Resumed;
        _input.QuickScreenOffTriggered -= QuickOff;
        _input.WakeKeyTriggered -= Wake;
        _input.EmergencyEscapeTriggered -= Escape;
        try { _input.Stop(); }
        finally
        {
            try { _screen.Leave(true); }
            finally
            {
                try { _privacy?.Dispose(); }
                finally { _power.ResetExecutionState(); }
            }
        }
    }
}
