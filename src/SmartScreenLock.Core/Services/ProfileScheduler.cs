using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public enum ProfileSource { Coffee, Manual, Wifi, Schedule, Default }
public readonly record struct ProfileDecision(string ProfileId, ProfileSource Source);

public static class ProfileScheduler
{
    public static ProfileDecision Evaluate(ProfileTriggers rules, string defaultId, string? coffeeId,
        string? manualId, string? ssid, TimeOnly now)
    {
        if (coffeeId != null) return new(coffeeId, ProfileSource.Coffee);
        if (manualId != null) return new(manualId, ProfileSource.Manual);
        if (rules.EnableWifiAutoSwitch && rules.WifiRules.FirstOrDefault(r => r.Ssid == ssid) is { } wifi)
            return new(wifi.ProfileId, ProfileSource.Wifi);
        if (rules.EnableScheduleAutoSwitch && rules.ScheduleRules.FirstOrDefault(r => r.Matches(now)) is { } schedule)
            return new(schedule.ProfileId, ProfileSource.Schedule);
        return new(defaultId, ProfileSource.Default);
    }
}
