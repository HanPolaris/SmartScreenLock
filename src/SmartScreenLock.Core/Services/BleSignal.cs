using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public sealed class BleSignal(TimeProvider clock, int threshold, int timeoutSeconds)
{
    private long? _last, _weakSince;
    private double _average;
    private bool _seenNearby;
    private bool Expired => _last is long last && clock.GetElapsedTime(last).TotalSeconds >= timeoutSeconds;
    public int? Rssi => _last == null || Expired ? null : (int)Math.Round(_average);

    public bool? Nearby => _last == null ? null : !Expired && _seenNearby &&
        (_weakSince is not long weak || clock.GetElapsedTime(weak).TotalSeconds < 3);

    public void Observe(int dbm)
    {
        if (_last == null || Expired)
        {
            _weakSince = null;
            _seenNearby = false;
            _average = dbm;
        }
        else _average = 0.4 * dbm + 0.6 * _average;
        _last = clock.GetTimestamp();
        if (_average < threshold) _weakSince ??= _last;
        else
        {
            _seenNearby = true;
            _weakSince = null;
        }
    }

    // A connected headset can stop advertising. In dual mode either positive signal proves presence.
    public static bool? Presence(DetectionMode mode, bool? connected, bool? nearby) => mode switch
    {
        DetectionMode.ConnectionOnly => connected,
        DetectionMode.BleRssi => nearby,
        _ => connected == true || nearby == true ? true : connected ?? nearby
    };
}
