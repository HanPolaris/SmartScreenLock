using NSubstitute;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;

namespace SmartScreenLock.Tests;

public sealed class PrivacyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly IVolumeService _volume = Substitute.For<IVolumeService>();
    private readonly IMediaTransportService _media = Substitute.For<IMediaTransportService>();
    private readonly IInputHookService _input = Substitute.For<IInputHookService>();
    private readonly IPowerService _power = Substitute.For<IPowerService>();
    private readonly IScreenService _screen = Substitute.For<IScreenService>();
    private readonly PrivacyController _privacy;
    private readonly PowerStateMachine _machine;
    private readonly PrivacyActions _options;

    public PrivacyTests()
    {
        var config = new AppConfig();
        _options = config.ActiveProfile.PrivacyActions;
        _options.MuteOnScreenOff = _options.MuteOnlyOnManualScreenOff = true;
        _volume.GetDefaultEndpoint().Returns(("headphones", false));
        _privacy = new(_volume, _media, new(_root, 7, TimeProvider.System));
        _machine = new(_power, _screen, _input, TimeProvider.System, config, _privacy);
        _machine.Apply(config);
    }

    [Fact]
    public void MuteBeforeOffAndRestoreOnlyOriginalEndpointOnce()
    {
        _machine.QuickOff();
        _volume.GetDefaultEndpoint().Returns(("speakers", true));
        _input.WakeKeyTriggered += Raise.Event<Action>();
        _machine.Dispose();
        Received.InOrder(() =>
        {
            _volume.SetMute("headphones", true);
            _screen.Enter(Arg.Any<Profile>(), Arg.Any<Hotkeys>());
            _volume.SetMute("headphones", false);
        });
        _volume.DidNotReceive().SetMute("speakers", Arg.Any<bool>());
    }

    [Fact]
    public void UserMutedEndpointIsNeverUnmutedEvenOnExit()
    {
        _volume.GetDefaultEndpoint().Returns(("headphones", true));
        _machine.QuickOff();
        _machine.Dispose();
        _volume.DidNotReceiveWithAnyArgs().SetMute(default!, default);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AutoOffHonorsBothSwitches(bool enabled, bool manualOnly)
    {
        _privacy.Enter(_options with { MuteOnScreenOff = enabled, MuteOnlyOnManualScreenOff = manualOnly }, false);
        _privacy.Leave(false);
        _volume.DidNotReceive().GetDefaultEndpoint();
    }

    [Fact]
    public void AutoOffCanMuteAndNormalWakeCanLeaveMuted()
    {
        _privacy.Enter(_options with { MuteOnlyOnManualScreenOff = false, RestoreMuteOnWake = false }, false);
        _privacy.Leave(false);
        _privacy.Dispose();
        _volume.Received(1).SetMute("headphones", true);
        _volume.DidNotReceive().SetMute("headphones", false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapeOrShutdownForcesRestoration(bool escape)
    {
        _options.RestoreMuteOnWake = false;
        _machine.QuickOff();
        if (escape) _input.EmergencyEscapeTriggered += Raise.Event<Action>();
        else _machine.Dispose();
        _volume.Received(1).SetMute("headphones", false);
        _screen.Received().Leave(true);
    }

    [Fact]
    public void RemainsMutedUntilUnlock()
    {
        _machine.QuickOff();
        _machine.LockOnDeparture();
        _volume.DidNotReceive().SetMute("headphones", false);
        _power.SessionLockChanged += Raise.Event<EventHandler<bool>>(_power, false);
        _volume.Received().SetMute("headphones", false);
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public async Task PauseOnlyWhenEnabledAndPlayingAsync(bool enabled, bool playing, int expected)
    {
        var session = Substitute.For<IMediaSession>();
        session.IsPlaying.Returns(playing);
        session.TryPauseAsync(Arg.Any<CancellationToken>()).Returns(true);
        _media.GetCurrentAsync(Arg.Any<CancellationToken>()).Returns(session);
        _options.PauseMediaOnScreenOff = enabled;
        _machine.QuickOff();
        await session.Received(expected).TryPauseAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void LateMediaSessionCannotPauseAfterWake()
    {
        var pending = new TaskCompletionSource<IMediaSession?>();
        CancellationToken token = default;
        _media.GetCurrentAsync(Arg.Do<CancellationToken>(t => token = t)).Returns(pending.Task);
        _options.PauseMediaOnScreenOff = true;
        _machine.QuickOff();
        _input.WakeKeyTriggered += Raise.Event<Action>();
        Assert.True(token.IsCancellationRequested);
        pending.SetResult(null);
    }

    [Fact]
    public void AudioFailureDoesNotPreventEmergencyExitOrPowerCleanup()
    {
        _machine.QuickOff();
        _volume.When(v => v.SetMute("headphones", false)).Do(_ => throw new InvalidOperationException("device lost"));
        _input.EmergencyEscapeTriggered += Raise.Event<Action>();
        _machine.Dispose();
        _screen.Received().Leave(true);
        _power.Received().ResetExecutionState();
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_root, "logs")));
    }

    [Fact]
    public void ExceptionDuringOverlayCleanupCannotSkipAudioAndPowerRestoration()
    {
        _machine.QuickOff();
        _screen.When(s => s.Leave(true)).Do(_ => throw new InvalidOperationException("overlay unavailable"));
        Assert.Throws<InvalidOperationException>(_machine.Dispose);
        _volume.Received(1).SetMute("headphones", false);
        _power.Received(1).ResetExecutionState();
    }

    public void Dispose()
    {
        _machine.Dispose();
        Directory.Delete(_root, true);
    }
}
