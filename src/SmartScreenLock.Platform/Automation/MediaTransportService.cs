using Windows.Media.Control;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Platform.Automation;

public sealed class MediaTransportService : IMediaTransportService
{
    public async Task<IMediaSession?> GetCurrentAsync(CancellationToken ct)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(ct);
        return manager.GetCurrentSession() is { } session ? new CurrentSession(session) : null;
    }

    private sealed class CurrentSession(GlobalSystemMediaTransportControlsSession session) : IMediaSession
    {
        public bool IsPlaying => session.GetPlaybackInfo().PlaybackStatus ==
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        public Task<bool> TryPauseAsync(CancellationToken ct) => session.TryPauseAsync().AsTask(ct);
    }
}
