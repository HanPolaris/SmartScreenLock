namespace SmartScreenLock.Core.Interfaces;

public interface IVolumeService
{
    (string Id, bool Muted) GetDefaultEndpoint();
    void SetMute(string endpointId, bool muted);
}

public interface IMediaTransportService
{
    Task<IMediaSession?> GetCurrentAsync(CancellationToken ct);
}

public interface IMediaSession
{
    bool IsPlaying { get; }
    Task<bool> TryPauseAsync(CancellationToken ct);
}
