using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Tests;

public class MultiMonitorTests
{
    private static readonly MonitorBounds Main = new(0, 0, 3840, 2160, "DISPLAY1", true);
    private static readonly MonitorBounds Left = new(-1920, -100, 1920, 1080, "DISPLAY2", false);

    [Fact]
    public void SelectionExcludesPrimaryAndUnselectedAndPreservesPhysicalCoordinates()
    {
        var selection = new MultiMonitorConfig { SecondaryMonitorDeviceNames = ["display1", "display2"] };
        var right = new MonitorBounds(3840, 0, 2560, 1440, "DISPLAY3", false);
        Assert.Equal([Left], selection.SelectSecondary([Left, Main, right]));
        Assert.Empty(selection.SelectSecondary([Main]));
        Assert.Empty(selection.SelectSecondary([Left with { IsPrimary = true }, right]));
        Assert.Empty(selection.SelectSecondary([Left, right]));
        Assert.Empty(new MultiMonitorConfig().SelectSecondary([Left, Main]));
    }

    [Fact]
    public void SecondaryShortcutIsInactiveOnSingleScreenAndDuringGlobalBlackout()
    {
        var matcher = new HotkeyMatcher
        {
            Secondary = new(77, TriggerType.Combination, 3),
            Wake = new(32, TriggerType.SingleKey, 0)
        };
        InputAction Press(bool blackout)
        {
            matcher.Reset(blackout, 0);
            matcher.Key(162, true, 1);
            matcher.Key(164, true, 2);
            return matcher.Key(77, true, 503);
        }
        Assert.Equal(InputAction.Pass, Press(false));
        matcher.SecondaryEnabled = true;
        Assert.Equal(InputAction.ToggleSecondary, Press(false));
        Assert.Equal(InputAction.Pass, matcher.Mouse(505));
        Assert.Equal(InputAction.Pass, matcher.Key(65, true, 506));
        Assert.Equal(InputAction.Block, Press(true));
    }

    [Fact]
    public void SecondaryDoubleTapHonorsReleaseAndTiming()
    {
        var matcher = new HotkeyMatcher { Secondary = new(163, TriggerType.DoubleTap, 0), SecondaryEnabled = true };
        Assert.Equal(InputAction.Pass, matcher.Key(163, true, 10));
        matcher.Key(163, false, 110);
        Assert.Equal(InputAction.ToggleSecondary, matcher.Key(163, true, 410));
    }
}
