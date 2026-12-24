using NSubstitute;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.StateMachine;

namespace SmartScreenLock.Tests;

public sealed class PowerStateMachineTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    private readonly Clock _clock = new();
    private readonly IPowerService _power = Substitute.For<IPowerService>();
    private readonly IInputHookService _input = Substitute.For<IInputHookService>();
    private readonly IScreenService _screen = Substitute.For<IScreenService>();
    private readonly AppConfig _config = new();
    private readonly PowerStateMachine _machine;
    private PowerPolicy Ac => _config.ActiveProfile.AcPolicy;

    public PowerStateMachineTests()
    {
        Ac.IdleScreenOffSeconds = 15;
        Ac.EnableDelayedLock = false;
        _power.GetPowerLineStatus().Returns(PowerLineStatus.Ac);
        _power.GetSystemIdleTime().Returns(TimeSpan.FromDays(1));
        _machine = new(_power, _screen, _input, _clock, _config);
        _machine.Apply(_config);
    }

    private void Advance(int seconds, PowerState expected)
    {
        _clock.Seconds += seconds;
        _machine.Tick();
        Assert.Equal(expected, _machine.State);
    }

    [Fact]
    public void ApplyingSettingsPreservesCoffeeDeadline()
    {
        _machine.KeepAwake(TimeSpan.FromSeconds(30));
        Advance(20, PowerState.KeepAwake);
        _machine.Apply(_config with { Hotkeys = new() });
        Advance(9, PowerState.KeepAwake);
        Advance(1, PowerState.Active);
    }

    [Fact]
    public void IdleFifteenSecondsAndFiveMinutesOffNeverLocksOrSleeps()
    {
        Advance(14, PowerState.Active);
        Advance(1, PowerState.ScreenOffAuto);
        _input.NonWakeInputBlocked += Raise.Event<Action>();
        for (int i = 0; i < 300; i++) Advance(1, PowerState.ScreenOffAuto);
        _power.DidNotReceive().LockWorkstation();
        _power.DidNotReceive().SuspendSystem(Arg.Any<bool>());
        _power.Received(11).SetExecutionState(false, true);
        _screen.Received(1).Enter(_config.ActiveProfile, _config.Hotkeys);
        _input.WakeKeyTriggered += Raise.Event<Action>();
        _screen.Received().Leave(true);
        Advance(14, PowerState.Active);
    }

    [Fact]
    public void ActualActivityAndDisabledTimeoutPreventAutoOff()
    {
        _power.GetSystemIdleTime().Returns(TimeSpan.FromSeconds(2));
        Advance(20, PowerState.Active);
        Ac.EnableIdleScreenOff = false;
        _power.GetSystemIdleTime().Returns(TimeSpan.FromHours(1));
        Advance(3600, PowerState.Active);
    }

    [Fact]
    public void DcSwitchReevaluatesImmediatelyAndCountsSleepFromScreenOff()
    {
        Ac.IdleScreenOffSeconds = 180;
        Advance(60, PowerState.Active);
        _power.PowerLineChanged += Raise.Event<EventHandler<PowerLineStatus>>(_power, PowerLineStatus.Dc);
        Assert.Equal(PowerState.ScreenOffAuto, _machine.State);
        Advance(59, PowerState.ScreenOffAuto);
        Advance(1, PowerState.Locked);
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, true);
        Advance(239, PowerState.Locked);
        Advance(1, PowerState.Sleeping);
        Advance(300, PowerState.Sleeping);
        _power.Received(1).LockWorkstation();
        _power.Received(1).SuspendSystem(false);
        _power.SystemResumed += Raise.Event();
        Advance(59, PowerState.Active);
        Advance(1, PowerState.ScreenOffAuto);
    }

    [Fact]
    public void SwitchingWhileOffPreservesOriginalDeadline()
    {
        Advance(15, PowerState.ScreenOffAuto);
        Advance(90, PowerState.ScreenOffAuto);
        _power.PowerLineChanged += Raise.Event<EventHandler<PowerLineStatus>>(_power, PowerLineStatus.Dc);
        _power.Received(1).LockWorkstation();
        _power.PowerLineChanged += Raise.Event<EventHandler<PowerLineStatus>>(_power, PowerLineStatus.Ac);
        Advance(3600, PowerState.Locked);
    }

    [Fact]
    public void QuickOffDoesNotInheritByDefault()
    {
        _power.PowerLineChanged += Raise.Event<EventHandler<PowerLineStatus>>(_power, PowerLineStatus.Dc);
        _input.QuickScreenOffTriggered += Raise.Event<Action>();
        Advance(3600, PowerState.ScreenOffManual);
        _power.DidNotReceive().LockWorkstation();
        _power.DidNotReceive().SuspendSystem(Arg.Any<bool>());
        _input.EmergencyEscapeTriggered += Raise.Event<Action>();
        _screen.Received().Leave(true);
        Advance(1, PowerState.Active);
    }

    [Fact]
    public void OptionalManualInheritanceReleasesInputAndOverlayBeforeLock()
    {
        _config.Hotkeys.QuickScreenOffInheritsDelayedLock = true;
        Ac.EnableDelayedLock = true;
        _machine.QuickOff();
        Advance(119, PowerState.ScreenOffManual);
        Advance(1, PowerState.Locked);
        Received.InOrder(() =>
        {
            _input.Stop();
            _screen.Leave(false);
            _power.LockWorkstation();
        });
    }

    [Fact]
    public void HibernateWithoutLockReleasesPowerFirst()
    {
        Ac.EnableDelayedPowerAction = true;
        Ac.PowerActionType = PowerActionType.Hibernate;
        Advance(15, PowerState.ScreenOffAuto);
        Advance(1800, PowerState.Sleeping);
        Received.InOrder(() =>
        {
            _input.Stop();
            _screen.Leave(false);
            _power.ResetExecutionState();
            _power.SuspendSystem(true);
        });
        _power.DidNotReceive().LockWorkstation();
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void CoffeeExpiryRestartsIdle(int minutes)
    {
        _machine.KeepAwake(TimeSpan.FromMinutes(minutes));
        Advance(minutes * 60 - 1, PowerState.KeepAwake);
        Advance(1, PowerState.Active);
        Advance(14, PowerState.Active);
        Advance(1, PowerState.ScreenOffAuto);
    }

    [Fact]
    public void IndefiniteCoffeeMayBeCancelledOrLockedExternally()
    {
        _machine.KeepAwake(null);
        Advance(86400, PowerState.KeepAwake);
        _machine.KeepAwake(TimeSpan.Zero);
        Advance(0, PowerState.Active);
        _machine.KeepAwake(null);
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, true);
        Advance(120, PowerState.Locked);
        _power.DidNotReceive().LockWorkstation();
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, false);
        Advance(14, PowerState.Active);
    }

    [Theory]
    [InlineData(ScreenOffMode.Hardware, false, false)]
    [InlineData(ScreenOffMode.HybridOverlay, true, false)]
    [InlineData(ScreenOffMode.HybridOverlay, false, true)]
    public void DisplayFlagsMatchEngineAndEmergencyWakeWorks(ScreenOffMode mode, bool backlight, bool display)
    {
        _config.ActiveProfile.ScreenOffMode = mode;
        _config.ActiveProfile.HybridAlsoTurnOffBacklight = backlight;
        _power.ClearReceivedCalls();
        _machine.QuickOff();
        _power.Received().SetExecutionState(display, true);
        _input.EmergencyEscapeTriggered += Raise.Event<Action>();
        Assert.Equal(PowerState.Active, _machine.State);
        _screen.Received().Leave(true);
    }

    [Fact]
    public void DisableAndDisposeReturnControl()
    {
        _machine.QuickOff();
        _machine.Apply(_config with { Enabled = false });
        _machine.QuickOff();
        Advance(300, PowerState.Active);
        _screen.Received().Leave(true);
        _input.Received().Stop();
        _power.Received(1).ResetExecutionState();
        _machine.Dispose();
        _power.Received(2).ResetExecutionState();
    }

    [Fact]
    public void FullBlockPausesAutoOffAndResetsIdleButAllowsExplicitOff()
    {
        _machine.SetExemption(new(ExemptionLevel.BlockScreenOff, "会议"));
        Advance(500, PowerState.Active);
        Assert.Equal(TimeSpan.Zero, _machine.Idle);
        _machine.SetExemption(ExemptionEvaluationResult.None);
        Advance(14, PowerState.Active);
        _machine.SetExemption(new(ExemptionLevel.BlockScreenOff, "全屏"));
        _machine.QuickOff();
        Assert.Equal(PowerState.ScreenOffManual, _machine.State);
    }

    [Theory]
    [InlineData(PowerActionType.Sleep, false)]
    [InlineData(PowerActionType.Hibernate, true)]
    public void PartialBlockAllowsOffAndLockAndPostponesSuspend(PowerActionType action, bool hibernate)
    {
        Ac.EnableDelayedLock = Ac.EnableDelayedPowerAction = true;
        Ac.PowerActionType = action;
        _machine.SetExemption(new(ExemptionLevel.BlockSleepOnly, "下载中"));
        Advance(15, PowerState.ScreenOffAuto);
        Advance(120, PowerState.Locked);
        Advance(1800, PowerState.Locked);
        _power.DidNotReceive().SuspendSystem(Arg.Any<bool>());
        _machine.SetExemption(ExemptionEvaluationResult.None);
        Advance(1, PowerState.Sleeping);
        _power.Received(1).SuspendSystem(hibernate);
    }

    [Fact]
    public void FullBlockAfterOffPreventsDelayedLockAndSleepButNotDepartureLock()
    {
        Ac.EnableDelayedLock = Ac.EnableDelayedPowerAction = true;
        Advance(15, PowerState.ScreenOffAuto);
        _machine.SetExemption(new(ExemptionLevel.BlockScreenOff, "摄像头"));
        Advance(3600, PowerState.ScreenOffAuto);
        _power.DidNotReceive().LockWorkstation();
        _machine.LockOnDeparture();
        _power.Received().LockWorkstation();
    }

    public void Dispose() => _machine.Dispose();
}
