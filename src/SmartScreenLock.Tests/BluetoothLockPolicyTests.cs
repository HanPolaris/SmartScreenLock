using NSubstitute;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;
using static SmartScreenLock.Core.StateMachine.BluetoothLockState;

namespace SmartScreenLock.Tests;

public sealed class BluetoothLockPolicyTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    private readonly Clock _clock = new();
    private readonly IBluetoothMonitor _monitor = Substitute.For<IBluetoothMonitor>();
    private readonly IPowerService _power = Substitute.For<IPowerService>();
    private readonly IInputHookService _input = Substitute.For<IInputHookService>();
    private readonly IScreenService _screen = Substitute.For<IScreenService>();
    private readonly PowerStateMachine _machine;
    private readonly BluetoothLockCoordinator _coordinator;
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly BluetoothLockConfig _config = new()
    {
        Enabled = true,
        WatchedDevices = [new("a", "AA", "耳机"), new("b", "BB", "手表")]
    };

    public BluetoothLockPolicyTests()
    {
        _machine = new(_power, _screen, _input, _clock, new());
        _machine.Apply(_machine.Config);
        _monitor.Error.Returns((string?)null);
        _monitor.IsLocalRadioEnabled.Returns(true);
        _coordinator = new(_monitor, _machine, _clock, new(_folder, 7, _clock));
    }

    private Task StartAsync() => _coordinator.ApplyAsync(_config, default);

    private void Devices(bool? a, bool? b)
    {
        _monitor.GetCurrentStates().Returns(new BluetoothDeviceRuntimeState[] { new("a", a), new("b", b) });
        _monitor.Changed += Raise.Event<Action>();
    }

    private void Advance(int seconds)
    {
        _clock.Seconds += seconds;
        _coordinator.Tick();
    }

    [Fact]
    public async Task DisabledNeverStartsAndStopsActiveWatchersAsync()
    {
        await _coordinator.ApplyAsync(new(), default);
        await _monitor.DidNotReceiveWithAnyArgs().StartAsync(default!, default);
        await StartAsync();
        Devices(true, true);
        Devices(false, false);
        Assert.Equal(GraceCountdown, _coordinator.State);
        _monitor.ClearReceivedCalls();
        await _coordinator.ApplyAsync(new(), default);
        _monitor.Received().Stop();
        _monitor.Changed += Raise.Event<Action>();
        Advance(90);
        Assert.Equal(Disabled, _coordinator.State);
        _monitor.DidNotReceive().GetCurrentStates();
        _power.DidNotReceive().LockWorkstation();
    }

    [Fact]
    public async Task AllRequiresBothAndLocksOnceAtDeadlineEvenWhenPowerManagementPausedAsync()
    {
        _machine.Apply(_machine.Config with { Enabled = false });
        await StartAsync();
        Devices(true, true);
        Devices(false, true);
        Advance(20);
        Assert.Equal(Monitoring, _coordinator.State);
        Devices(false, false);
        Assert.Equal(15, _coordinator.Remaining);
        Advance(14);
        Assert.Equal(1, _coordinator.Remaining);
        _power.DidNotReceive().LockWorkstation();
        Advance(1);
        Advance(60);
        Assert.Equal(SessionLocked, _coordinator.State);
        _power.Received(1).LockWorkstation();
    }

    [Fact]
    public async Task AnyCancellationRequiresNewDepartureAsync()
    {
        _config.MultiDevicePolicy = MultiDevicePolicy.AnyDisconnected;
        _config.GracePeriodSeconds = 5;
        await StartAsync();
        Devices(true, true);
        Devices(false, true);
        Assert.Equal("耳机", _coordinator.DepartedNames);
        _coordinator.Cancel();
        Devices(false, true);
        Advance(300);
        Assert.Equal(Monitoring, _coordinator.State);
        Devices(true, true);
        Devices(false, true);
        Advance(4);
        _power.DidNotReceive().LockWorkstation();
        Advance(1);
        _power.Received(1).LockWorkstation();
    }

    [Fact]
    public async Task AllCancellationRearmsWhenOneDeviceReturnsThenLeavesAsync()
    {
        await StartAsync();
        Devices(true, true);
        Devices(false, false);
        _coordinator.Cancel();
        Advance(100);
        _power.DidNotReceive().LockWorkstation();
        Devices(false, true);
        Devices(false, false);
        Advance(15);
        _power.Received().LockWorkstation();
    }

    [Fact]
    public async Task ReconnectBeforeDeadlineCancelsImmediatelyAsync()
    {
        await StartAsync();
        Devices(true, true);
        Devices(false, false);
        Advance(14);
        Devices(true, false);
        Assert.Equal(Monitoring, _coordinator.State);
        Assert.Equal(0, _coordinator.Remaining);
        Advance(300);
        _power.DidNotReceive().LockWorkstation();
    }

    [Theory]
    [InlineData(false, BluetoothLockState.RadioOff)]
    [InlineData(null, BluetoothLockState.Unavailable)]
    public async Task RadioLossAtDeadlinePausesAndRecoveryNeedsNewDepartureAsync(bool? radio, BluetoothLockState state)
    {
        await StartAsync();
        Devices(true, true);
        Devices(false, false);
        _monitor.IsLocalRadioEnabled.Returns(radio);
        Advance(15);
        Assert.Equal(state, _coordinator.State);
        _monitor.IsLocalRadioEnabled.Returns(true);
        Devices(false, false);
        Advance(300);
        Assert.Equal(Monitoring, _coordinator.State);
        _power.DidNotReceive().LockWorkstation();
    }

    [Fact]
    public async Task ExplicitOptOutStillRequiresGraceAsync()
    {
        _config.PauseWhenLocalRadioOff = false;
        await StartAsync();
        Devices(true, true);
        _monitor.IsLocalRadioEnabled.Returns(false);
        _monitor.Changed += Raise.Event<Action>();
        Advance(14);
        _power.DidNotReceive().LockWorkstation();
        Advance(1);
        _power.Received().LockWorkstation();
    }

    [Fact]
    public async Task MissingOrInitiallyOfflineDevicesAndFaultsNeverCauseLockAsync()
    {
        await StartAsync();
        Advance(30);
        Devices(false, false);
        Advance(30);
        Devices(true, null);
        Devices(false, null);
        Advance(30);
        _monitor.Error.Returns("scanner stopped");
        Devices(false, false);
        Advance(30);
        Assert.Equal(Unavailable, _coordinator.State);
        _power.DidNotReceive().LockWorkstation();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReconnectCanWakeOnlyBeforeSessionLockAsync(bool wake)
    {
        _config.WakeScreenOnReconnectIfNotLocked = wake;
        await StartAsync();
        _machine.QuickOff();
        Devices(true, true);
        Devices(false, false);
        Devices(true, false);
        Assert.Equal(!wake, _machine.IsOff);
        Devices(false, false);
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, true);
        Devices(true, true);
        Advance(60);
        Assert.Equal(PowerState.Locked, _machine.State);
        _screen.Received(wake ? 1 : 0).Leave(true);
        _power.DidNotReceive().LockWorkstation();
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, false);
        Assert.Equal(Monitoring, _coordinator.State);
    }

    [Fact]
    public async Task FinishingInitialEnumerationDoesNotWakeScreenAsync()
    {
        _machine.QuickOff();
        await StartAsync();
        Devices(false, false);
        Devices(true, false);
        Assert.True(_machine.IsOff);
        Devices(false, false);
        _coordinator.Cancel();
        Devices(true, false);
        Assert.False(_machine.IsOff);
    }

    [Fact]
    public async Task LockReleasesHooksAndBlackoutBeforeWindowsCallAsync()
    {
        await StartAsync();
        _machine.QuickOff();
        Devices(true, true);
        Devices(false, false);
        Advance(15);
        Received.InOrder(() => { _input.Stop(); _screen.Leave(false); _power.LockWorkstation(); });
    }

    [Fact]
    public async Task DelayedStartupCannotReactivateAfterDisableAsync()
    {
        var pending = new TaskCompletionSource();
        _monitor.StartAsync(_config, default).Returns(pending.Task);
        var starting = StartAsync();
        await _coordinator.ApplyAsync(new(), default);
        pending.SetResult();
        await starting;
        Devices(true, true);
        Devices(false, false);
        Advance(20);
        Assert.Equal(Disabled, _coordinator.State);
        _power.DidNotReceive().LockWorkstation();
    }

    [Fact]
    public void WeakFirstSampleCannotArmOrRearmADevice()
    {
        var signal = new BleSignal(_clock, -82, 12);
        signal.Observe(-94);
        Assert.NotEqual(true, signal.Nearby);
        _clock.Seconds += 3;
        Assert.False(signal.Nearby);
        signal.Observe(-50);
        Assert.True(signal.Nearby);
        _clock.Seconds += 15;
        Assert.False(signal.Nearby);
        signal.Observe(-96);
        Assert.False(signal.Nearby);
    }

    [Fact]
    public async Task AnyDoesNotUseFirstDevicesDeadlineAfterItReturnsAsync()
    {
        _config.MultiDevicePolicy = MultiDevicePolicy.AnyDisconnected;
        await StartAsync();
        Devices(true, true);
        Devices(false, true);
        Advance(13);
        Devices(false, false);
        Advance(1);
        Devices(true, false);
        Advance(1);
        _power.DidNotReceive().LockWorkstation();
        Assert.Equal(13, _coordinator.Remaining);
        Advance(13);
        _power.Received().LockWorkstation();
    }

    [Fact]
    public async Task RadioStateEventCancelsImmediatelyOnlyRearmsAfterPresenceAsync()
    {
        await StartAsync();
        Devices(true, true);
        Devices(false, false);
        _monitor.IsLocalRadioEnabled.Returns(false);
        _monitor.Changed += Raise.Event<Action>();
        Assert.Equal(RadioOff, _coordinator.State);
        Assert.Equal(0, _coordinator.Remaining);
        _monitor.IsLocalRadioEnabled.Returns(true);
        Devices(false, false);
        Advance(20);
        _power.DidNotReceive().LockWorkstation();
        Devices(true, false);
        Devices(false, false);
        Advance(15);
        _power.Received().LockWorkstation();
    }

    [Fact]
    public void SignalSmoothingWeakDurationTimeoutAndRecovery()
    {
        var signal = new BleSignal(_clock, -82, 12);
        Assert.Null(signal.Nearby);
        signal.Observe(-70);
        signal.Observe(-90);
        Assert.Equal(-78, signal.Rssi);
        signal.Observe(-98);
        _clock.Seconds += 2;
        Assert.True(signal.Nearby);
        signal.Observe(-60);
        _clock.Seconds += 2;
        Assert.True(signal.Nearby);
        signal.Observe(-100);
        _clock.Seconds += 3;
        Assert.False(signal.Nearby);
        signal.Observe(-60);
        Assert.True(signal.Nearby);
        _clock.Seconds += 12;
        Assert.False(signal.Nearby);
        Assert.Null(signal.Rssi);
        signal.Observe(-65);
        Assert.Equal(-65, signal.Rssi);
        Assert.True(signal.Nearby);
    }

    [Theory]
    [InlineData(DetectionMode.Dual, true, false, true)]
    [InlineData(DetectionMode.Dual, false, true, true)]
    [InlineData(DetectionMode.Dual, false, false, false)]
    [InlineData(DetectionMode.Dual, null, null, null)]
    [InlineData(DetectionMode.ConnectionOnly, false, true, false)]
    [InlineData(DetectionMode.BleRssi, true, false, false)]
    public void DetectionUsesSelectedChannel(DetectionMode mode, bool? connection, bool? signal, bool? expected) =>
        Assert.Equal(expected, BleSignal.Presence(mode, connection, signal));

    [Fact]
    public void LegacyConfigUsesDisabledDefaultsAndRoundTripsWatchedDevices()
    {
        File.WriteAllText(Path.Combine(_folder, "portable.flag"), "");
        File.WriteAllText(Path.Combine(_folder, "config.json"), "{}");
        var store = new ConfigService(_folder);
        var config = store.Load();
        Assert.False(config.BluetoothLock.Enabled);
        Assert.Equal(15, config.BluetoothLock.GracePeriodSeconds);
        store.Save(config with { BluetoothLock = _config });
        Assert.Equal(_config.WatchedDevices, store.Load().BluetoothLock.WatchedDevices);
        _config.GracePeriodSeconds = 4;
        Assert.Throws<InvalidDataException>(() => store.Save(config with { BluetoothLock = _config }));
    }

    public void Dispose()
    {
        _coordinator.Dispose();
        _machine.Dispose();
        Directory.Delete(_folder, true);
    }
}
