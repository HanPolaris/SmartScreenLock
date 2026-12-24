using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Platform.Exemptions;

public sealed class ExemptionEvaluator(FullscreenDetector fullscreen, MediaCaptureDetector media,
    SystemLoadMonitor load, IProcessMonitor processes, IDispatcherService dispatcher, EventLogService log) : IExemptionEvaluator
{
    private readonly HashSet<string> _failures = [];

    private T Read<T>(string detector, Func<T> probe)
    {
        try
        {
            var value = probe();
            _failures.Remove(detector);
            return value;
        }
        catch (Exception ex)
        {
            if (_failures.Add(detector)) dispatcher.Post(() => log.Write("检测异常", detector, ex.Message));
            return default!;
        }
    }

    public Task<ExemptionEvaluationResult> EvaluateAsync(ExemptionConfig config, CancellationToken ct) =>
        Task.Run(() =>
        {
            var sample = new ExemptionSnapshot(
                config.BlockOnFullscreenApp ? Read("全屏", fullscreen.Detect) : null,
                config.BlockOnCameraOrMicInUse && Read("摄像头", () => media.InUse("webcam")),
                config.BlockOnCameraOrMicInUse && Read("麦克风", () => media.InUse("microphone")),
                config.BlockOnAudioPlaying && Read("音频", media.AudioPlaying),
                config.AllowScreenOffButBlockSleepOnHighCpu ? Read("CPU", load.CpuPercent) : null,
                config.AllowScreenOffButBlockSleepOnHighNetwork ? Read("网络", load.NetworkKBps) : null,
                config.ProcessWhitelist.Length != 0 ? Read("进程", processes.GetRunningProcesses) : null);
            ct.ThrowIfCancellationRequested();
            return ExemptionEngine.Evaluate(config, sample);
        }, ct);
}
