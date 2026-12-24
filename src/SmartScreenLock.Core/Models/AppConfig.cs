using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartScreenLock.Core.Models;

public enum ScreenOffMode { Hardware, HybridOverlay }
public enum PowerActionType { Sleep, Hibernate }
public enum TriggerType { SingleKey, Combination, DoubleTap }
public enum Modifier { Control, Alt, Shift, Win }

public sealed record HotkeyBinding(TriggerType TriggerType, Modifier[] Modifiers, string Key, bool Enabled = true)
{
    public override string ToString() => TriggerType == TriggerType.DoubleTap ? $"双击 {Key}"
        : string.Join(" + ", Modifiers.Select(m => m == Modifier.Control ? "Ctrl" : m.ToString()).Append(Key));
}

public sealed record Hotkeys
{
    public HotkeyBinding QuickScreenOff { get; set; } = new(TriggerType.Combination, [Modifier.Control, Modifier.Alt], "B");
    public HotkeyBinding WakeKey { get; set; } = new(TriggerType.SingleKey, [], "Space");
    public HotkeyBinding SecondaryMonitorToggle { get; set; } = new(TriggerType.Combination, [Modifier.Control, Modifier.Alt], "M");
    public bool QuickScreenOffInheritsDelayedLock { get; set; }
}

public sealed record PowerPolicy
{
    public bool EnableIdleScreenOff { get; set; } = true;
    public int IdleScreenOffSeconds { get; set; } = 180;
    public bool EnableDelayedLock { get; set; }
    public int DelayedLockAfterScreenOffSeconds { get; set; } = 120;
    public bool EnableDelayedPowerAction { get; set; }
    public int DelayedPowerActionAfterScreenOffSeconds { get; set; } = 1800;
    public PowerActionType PowerActionType { get; set; }

    public string? Validate()
    {
        if (IdleScreenOffSeconds is < 10 or > 14400) return "息屏时间应在 10 秒至 240 分钟之间";
        if (DelayedLockAfterScreenOffSeconds is < 60 or > 7200) return "锁屏延迟应在 1 至 120 分钟之间";
        if (DelayedPowerActionAfterScreenOffSeconds < 60) return "睡眠或休眠延迟至少为 1 分钟";
        if (EnableDelayedLock && EnableDelayedPowerAction &&
            DelayedPowerActionAfterScreenOffSeconds < DelayedLockAfterScreenOffSeconds)
            return "睡眠或休眠时间不能早于锁屏时间";
        return null;
    }
}

public sealed record Profile(string Id, string Name, PowerPolicy AcPolicy, PowerPolicy DcPolicy)
{
    public PrivacyActions PrivacyActions { get; init; } = new();
    public ExemptionConfig Exemptions { get; init; } = new();
    public ScreenOffMode ScreenOffMode { get; set; } = ScreenOffMode.HybridOverlay;
    public bool HybridAlsoTurnOffBacklight { get; set; } = true;
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public enum ThemeMode { System, Light, Dark }

public sealed record GeneralSettings
{
    public bool AutoStartOnBoot { get; init; }
    public bool RunAsAdmin { get; init; }
    public ThemeMode Theme { get; init; }
    public int LogRetentionDays { get; init; } = 7;
    public bool StartMinimizedToTray { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record AppConfig
{
    public int SchemaVersion { get; init; } = 1;
    public bool Enabled { get; set; } = true;
    public string ActiveProfileId { get; set; } = "office-privacy";
    public GeneralSettings General { get; set; } = new();
    public ProfileTriggers ProfileTriggers { get; set; } = new();
    public MultiMonitorConfig MultiMonitor { get; init; } = new();
    public BluetoothLockConfig BluetoothLock { get; set; } = new();
    public Hotkeys Hotkeys { get; set; } = new();
    public Profile[] Profiles { get; init; } = Defaults();
    [JsonIgnore] public Profile ActiveProfile => Profiles.Single(p => p.Id == ActiveProfileId);
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    private static Profile[] Defaults()
    {
        var office = new PowerPolicy { EnableDelayedLock = true };
        var travel = office with { IdleScreenOffSeconds = 60, DelayedLockAfterScreenOffSeconds = 60,
            EnableDelayedPowerAction = true, DelayedPowerActionAfterScreenOffSeconds = 300 };
        var home = new PowerPolicy { IdleScreenOffSeconds = 600 };
        return [
            new("office-privacy", "办公隐私", office, travel)
            {
                PrivacyActions = new() { MuteOnScreenOff = true, MuteOnlyOnManualScreenOff = true }
            },
            new("home-idle", "居家挂机", home, home with { }) { HybridAlsoTurnOffBacklight = false },
            new("travel", "出差省电", office with { }, travel with { }) { ScreenOffMode = ScreenOffMode.Hardware }
        ];
    }
}
