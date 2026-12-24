using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using static SmartScreenLock.Core.Services.InputAction;

namespace SmartScreenLock.Tests;

public class HotkeyMatcherTests
{
    private readonly HotkeyMatcher _matcher = new()
    {
        Quick = new(66, TriggerType.Combination, 3),
        Wake = new(32, TriggerType.SingleKey, 0)
    };

    [Fact]
    public void ExactCombinationIncludingRightModifiersAndNoRepeat()
    {
        Assert.Equal(Pass, _matcher.Key(163, true, 0));
        Assert.Equal(Pass, _matcher.Key(165, true, 1));
        Assert.Equal(QuickOff, _matcher.Key(66, true, 2));
        Assert.Equal(Pass, _matcher.Key(66, true, 3));
        _matcher.Key(66, false, 4);
        _matcher.Key(160, true, 5);
        Assert.Equal(Pass, _matcher.Key(66, true, 6));
    }

    [Theory]
    [InlineData(32, 350, true)]
    [InlineData(163, 350, true)]
    [InlineData(165, 351, false)]
    public void DoubleTapUsesReleaseAndRequiresDistinctPresses(int key, int gap, bool match)
    {
        _matcher.Quick = new(key, TriggerType.DoubleTap, 0);
        Assert.Equal(Pass, _matcher.Key(key, true, 0));
        Assert.Equal(Pass, _matcher.Key(key, true, 200));
        _matcher.Key(key, false, 500);
        Assert.Equal(match ? QuickOff : Pass, _matcher.Key(key, true, 500 + gap));
    }

    [Fact]
    public void AnotherKeyCancelsDoubleTap()
    {
        _matcher.Quick = new(32, TriggerType.DoubleTap, 0);
        _matcher.Key(32, true, 0);
        _matcher.Key(32, false, 10);
        _matcher.Key(65, true, 20);
        _matcher.Key(65, false, 30);
        Assert.Equal(Pass, _matcher.Key(32, true, 40));
    }

    [Fact]
    public void DebounceAndThirdMistakeHint()
    {
        _matcher.Reset(true, 0);
        Assert.Equal(Block, _matcher.Key(32, true, 499));
        _matcher.Key(32, false, 500);
        Assert.Equal(Block, _matcher.Mouse(500));
        Assert.Equal(Block, _matcher.Key(65, true, 501));
        Assert.Equal(Block, _matcher.Key(66, true, 502));
        Assert.Equal(Hint, _matcher.Key(67, true, 503));
        Assert.Equal(Wake, _matcher.Key(32, true, 504));
    }

    [Fact]
    public void AnyInputAfterGraceOrDedicatedCombination()
    {
        _matcher.Reset(true, 0);
        _matcher.Wake = null;
        Assert.Equal(Block, _matcher.Mouse(499));
        Assert.Equal(Wake, _matcher.Mouse(500));
        Assert.Equal(Wake, _matcher.Key(65, true, 500));
        _matcher.Wake = new(32, TriggerType.Combination, 4);
        _matcher.Key(161, true, 501);
        Assert.Equal(Wake, _matcher.Key(32, true, 502));
    }

    [Fact]
    public void EscapeAlwaysRequiresContinuousHoldAndSurvivesRepeat()
    {
        _matcher.Reset(true, 0);
        Assert.Equal(BlockSilent, _matcher.Key(27, true, 1));
        _matcher.Key(27, false, 2999);
        Assert.False(_matcher.EscapeDue(3100));
        Assert.Equal(BlockSilent, _matcher.Key(27, true, 3200));
        Assert.Equal(BlockSilent, _matcher.Key(27, true, 6100));
        Assert.False(_matcher.EscapeDue(6199));
        Assert.Equal(Escape, _matcher.Key(27, true, 6200));
        Assert.True(_matcher.EscapeDue(6200));
        _matcher.Reset(false, 6201);
        Assert.False(_matcher.EscapeDue(10000));
    }

    [Fact]
    public void EscapeCanStillServeAsConfiguredWakeKey()
    {
        _matcher.Wake = new(27, TriggerType.SingleKey, 0);
        _matcher.Reset(true, 0);
        Assert.Equal(BlockSilent, _matcher.Key(27, true, 200));
        _matcher.Key(27, false, 250);
        Assert.Equal(Wake, _matcher.Key(27, true, 600));
    }

    [Fact]
    public void EscapeReleasedBetweenTimerTicksStillExits()
    {
        _matcher.Reset(true, 0);
        _matcher.Key(27, true, 300);
        Assert.Equal(Escape, _matcher.Key(27, false, 3300));
    }

    [Fact]
    public void DebouncedPressCannotStartDoubleTap()
    {
        _matcher.Reset(true, 0);
        _matcher.Wake = new(32, TriggerType.DoubleTap, 0);
        _matcher.Key(32, true, 450);
        _matcher.Key(32, false, 510);
        Assert.Equal(Block, _matcher.Key(32, true, 620));
        _matcher.Key(32, false, 670);
        Assert.Equal(Wake, _matcher.Key(32, true, 900));
    }

    [Theory]
    [InlineData(76, 8)]
    [InlineData(46, 3)]
    [InlineData(9, 2)]
    [InlineData(115, 2)]
    public void ReservedKeysRejected(int key, int mask) =>
        Assert.NotNull(new KeyGesture(key, TriggerType.Combination, mask).Validate());

    [Fact]
    public void SingleKeyShadowsDoubleTap()
    {
        var key = new KeyGesture(32, TriggerType.SingleKey, 0);
        Assert.True(key.ConflictsWith(new(32, TriggerType.DoubleTap, 0)));
        Assert.False(key.ConflictsWith(new(32, TriggerType.Combination, 4)));
    }
}
