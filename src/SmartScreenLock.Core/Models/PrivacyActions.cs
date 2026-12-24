namespace SmartScreenLock.Core.Models;

public sealed record PrivacyActions
{
    public bool MuteOnScreenOff { get; set; }
    public bool MuteOnlyOnManualScreenOff { get; set; }
    public bool RestoreMuteOnWake { get; set; } = true;
    public bool PauseMediaOnScreenOff { get; set; }
}
