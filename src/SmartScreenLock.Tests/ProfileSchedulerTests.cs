using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Tests;

public class ProfileSchedulerTests
{
    private static readonly ProfileTriggers Rules = new()
    {
        EnableWifiAutoSwitch = true, WifiRules = [new("Home", "home")],
        EnableScheduleAutoSwitch = true,
        ScheduleRules = [new("22:00", "08:00", "night"), new("07:30", "09:00", "morning")]
    };

    [Theory]
    [InlineData("coffee", "manual", "Home", "coffee", ProfileSource.Coffee)]
    [InlineData(null, "manual", "Home", "manual", ProfileSource.Manual)]
    [InlineData(null, null, "Home", "home", ProfileSource.Wifi)]
    [InlineData(null, null, "home", "night", ProfileSource.Schedule)]
    [InlineData(null, null, null, "night", ProfileSource.Schedule)]
    public void AppliesHighestPriority(string? coffee, string? manual, string? ssid, string id, ProfileSource source)
    {
        Assert.Equal(new ProfileDecision(id, source),
            ProfileScheduler.Evaluate(Rules, "office", coffee, manual, ssid, TimeOnly.MinValue));
    }

    [Theory]
    [InlineData(21, 59, "office")]
    [InlineData(22, 0, "night")]
    [InlineData(0, 0, "night")]
    [InlineData(7, 59, "night")]
    [InlineData(8, 0, "morning")]
    [InlineData(9, 0, "office")]
    public void UsesLocalHalfOpenIntervalsInListOrder(int hour, int minute, string expected)
    {
        var result = ProfileScheduler.Evaluate(Rules, "office", null, null, null, new(hour, minute));
        Assert.Equal(expected, result.ProfileId);
    }

    [Fact]
    public void DisabledTriggersCannotOverrideDefault()
    {
        var off = Rules with { EnableWifiAutoSwitch = false, EnableScheduleAutoSwitch = false };
        Assert.Equal(new ProfileDecision("office", ProfileSource.Default),
            ProfileScheduler.Evaluate(off, "office", null, null, "Home", TimeOnly.MinValue));
    }

    [Theory]
    [InlineData("22:00", "22:00")]
    [InlineData("24:00", "08:00")]
    [InlineData("12:60", "08:00")]
    [InlineData("8:00", "09:00")]
    public void RejectsInvalidTimes(string start, string end)
    {
        Assert.False(new ScheduleRule(start, end, "night").Valid);
    }
}
