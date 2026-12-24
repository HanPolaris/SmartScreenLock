using System.Globalization;
using System.Text;

namespace SmartScreenLock.Core.Models;

public sealed record WifiRule(string Ssid, string ProfileId);

public sealed record ScheduleRule(string StartTime, string EndTime, string ProfileId)
{
    private static TimeOnly Parse(string time) => TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture);

    public bool Matches(TimeOnly time) => time.IsBetween(Parse(StartTime), Parse(EndTime));

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => TimeOnly.TryParseExact(StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
        && TimeOnly.TryParseExact(EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
        && start != end;
}

public sealed record ProfileTriggers
{
    public bool EnableWifiAutoSwitch { get; init; }
    public WifiRule[] WifiRules { get; init; } = [];
    public bool EnableScheduleAutoSwitch { get; init; }
    public ScheduleRule[] ScheduleRules { get; init; } = [];

    public void Validate(HashSet<string> ids)
    {
        var networks = new HashSet<string>(StringComparer.Ordinal);
        if (WifiRules == null || WifiRules.Any(r => r == null || !ids.Contains(r.ProfileId)
            || string.IsNullOrWhiteSpace(r.Ssid) || Encoding.UTF8.GetByteCount(r.Ssid) > 32 || !networks.Add(r.Ssid)))
            throw new InvalidDataException("请检查 Wi-Fi 规则，名称须唯一且不超过 32 字节，并指定有效情景");
        if (ScheduleRules == null || ScheduleRules.Any(r => r == null || !ids.Contains(r.ProfileId) || !r.Valid))
            throw new InvalidDataException("请指定有效情景和不同的起止时间，使用 24 小时制 HH:mm");
    }
}
