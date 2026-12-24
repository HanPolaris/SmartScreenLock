using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public sealed class PrivacyController(IVolumeService volume, IMediaTransportService media, EventLogService log) : IDisposable
{
    private CancellationTokenSource? _pause;
    private string? _mutedEndpoint;
    private bool _restore;

    public void Enter(PrivacyActions options, bool manual)
    {
        if (options.MuteOnScreenOff && (!options.MuteOnlyOnManualScreenOff || manual))
        {
            try
            {
                var (id, muted) = volume.GetDefaultEndpoint();
                if (!muted)
                {
                    volume.SetMute(id, true);
                    _mutedEndpoint = id;
                    _restore = options.RestoreMuteOnWake;
                }
            }
            catch (Exception ex) { log.Write("异常", "息屏静音", ex.Message); }
        }
        if (!options.PauseMediaOnScreenOff) return;
        _pause = new();
        _ = PauseAsync(_pause.Token);
    }

    private async Task PauseAsync(CancellationToken ct)
    {
        try
        {
            var session = await media.GetCurrentAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (session?.IsPlaying == true && !await session.TryPauseAsync(ct))
                log.Write("隐私", "暂停媒体", "播放器未接受暂停请求");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { log.Write("异常", "暂停媒体", ex.Message); }
    }

    public void Leave(bool emergency)
    {
        _pause?.Cancel();
        _pause?.Dispose();
        _pause = null;
        if (_mutedEndpoint == null) return;
        try
        {
            if (_restore || emergency) volume.SetMute(_mutedEndpoint, false);
            _mutedEndpoint = null;
        }
        catch (Exception ex) { log.Write("异常", "恢复静音状态", ex.Message); }
    }

    public void Dispose() => Leave(emergency: true);
}
