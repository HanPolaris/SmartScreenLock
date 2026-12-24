using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public static class ExemptionEngine
{
    public static ExemptionEvaluationResult Evaluate(ExemptionConfig config, ExemptionSnapshot sample)
    {
        var full = new List<string>();
        var sleep = new List<string>();
        if (config.BlockOnFullscreenApp && sample.Fullscreen is { } name) full.Add($"全屏或演示 · {name}");
        if (config.BlockOnCameraOrMicInUse)
        {
            if (sample.Camera) full.Add("摄像头使用中");
            if (sample.Microphone) full.Add("麦克风使用中");
        }
        if (config.BlockOnAudioPlaying && sample.Audio) full.Add("音频播放中");
        if (sample.Processes != null)
        {
            foreach (var rule in config.ProcessWhitelist)
            {
                if (!sample.Processes.Contains(rule.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;
                (rule.Level == ExemptionLevel.BlockScreenOff ? full : sleep).Add($"白名单 · {rule.ProcessName}");
            }
        }
        if (config.AllowScreenOffButBlockSleepOnHighCpu && sample.Cpu > config.HighCpuThresholdPercent)
            sleep.Add($"CPU {sample.Cpu:F1}%（阈值 {config.HighCpuThresholdPercent}%）");
        if (config.AllowScreenOffButBlockSleepOnHighNetwork && sample.NetworkKBps > config.HighNetworkThresholdKBps)
            sleep.Add($"网络 {sample.NetworkKBps:F0} KB/s（阈值 {config.HighNetworkThresholdKBps} KB/s）");

        if (full.Count != 0) return new(ExemptionLevel.BlockScreenOff, string.Join("、", full));
        return sleep.Count != 0 ? new(ExemptionLevel.BlockSleepOnly, string.Join("、", sleep)) : ExemptionEvaluationResult.None;
    }
}
