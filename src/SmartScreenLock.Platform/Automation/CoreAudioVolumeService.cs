using NAudio.CoreAudioApi;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Platform.Automation;

public sealed class CoreAudioVolumeService : IVolumeService
{
    public (string Id, bool Muted) GetDefaultEndpoint()
    {
        using var enumerator = new MMDeviceEnumerator();
        using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return (endpoint.ID, endpoint.AudioEndpointVolume.Mute);
    }

    public void SetMute(string endpointId, bool muted)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var endpoint = enumerator.GetDevice(endpointId);
        endpoint.AudioEndpointVolume.Mute = muted;
    }
}
