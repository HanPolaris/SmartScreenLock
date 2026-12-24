namespace SmartScreenLock.Core.Models;

public enum ExemptionLevel { None, BlockSleepOnly, BlockScreenOff }
public sealed record ProcessRule(string ProcessName, ExemptionLevel Level);

public sealed record ExemptionConfig
{
    public bool BlockOnFullscreenApp { get; set; } = true;
    public bool BlockOnCameraOrMicInUse { get; set; } = true;
    public bool BlockOnAudioPlaying { get; set; }
    public bool AllowScreenOffButBlockSleepOnHighCpu { get; set; } = true;
    public int HighCpuThresholdPercent { get; set; } = 25;
    public bool AllowScreenOffButBlockSleepOnHighNetwork { get; set; } = true;
    public int HighNetworkThresholdKBps { get; set; } = 500;
    public ProcessRule[] ProcessWhitelist { get; set; } = [];

    public void Validate()
    {
        if (HighCpuThresholdPercent is < 1 or > 100 || HighNetworkThresholdKBps < 1)
            throw new InvalidDataException("CPU 阈值应为 1–100%，网络阈值至少为 1 KB/s");
        if (ProcessWhitelist == null || ProcessWhitelist.Any(r => r == null ||
            string.IsNullOrWhiteSpace(r.ProcessName) || r.Level == ExemptionLevel.None))
            throw new InvalidDataException("请检查进程白名单和豁免级别");
    }
}

public sealed record ExemptionSnapshot(string? Fullscreen = null, bool Camera = false,
    bool Microphone = false, bool Audio = false, double? Cpu = null, double? NetworkKBps = null,
    IReadOnlyCollection<string>? Processes = null);

public sealed record ExemptionEvaluationResult(ExemptionLevel Level, string Reason)
{
    public static readonly ExemptionEvaluationResult None = new(ExemptionLevel.None, "");
    public bool BlocksScreen => Level == ExemptionLevel.BlockScreenOff;
    public bool BlocksSleep => Level != ExemptionLevel.None;
}
