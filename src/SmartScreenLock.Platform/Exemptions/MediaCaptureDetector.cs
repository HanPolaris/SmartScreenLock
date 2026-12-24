using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace SmartScreenLock.Platform.Exemptions;

public sealed class MediaCaptureDetector
{
    public bool InUse(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + capability);
        return root != null && Active(root);
    }

    private static bool Active(RegistryKey key)
    {
        if (key.GetValue("LastUsedTimeStart") is long start && start > 0 &&
            key.GetValue("LastUsedTimeStop") is long stop && stop == 0) return true;
        foreach (var name in key.GetSubKeyNames())
        {
            using var child = key.OpenSubKey(name);
            if (child != null && Active(child)) return true;
        }
        return false;
    }

    public bool AudioPlaying()
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using var device = endpoint;
            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (session.State == AudioSessionState.AudioSessionStateActive) return true;
            }
        }
        return false;
    }
}
