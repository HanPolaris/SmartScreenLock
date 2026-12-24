using System.Net.NetworkInformation;
using Microsoft.Win32;
using SmartScreenLock.Core.Services;
using static SmartScreenLock.Platform.Native.NativeMethods;

namespace SmartScreenLock.Platform.Exemptions;

public sealed class SystemLoadMonitor(TimeProvider clock)
{
    private readonly LoadWindow _cpu = new(), _network = new();
    private (long At, ulong Idle, ulong Total)? _times;
    private long? _networkAt;
    private Dictionary<string, long> _bytes = [];
    private readonly HashSet<string> _physical = new(StringComparer.OrdinalIgnoreCase);
    private long? _adapterScan;

    public double? CpuPercent()
    {
        Check(GetSystemTimes(out var idle, out var kernel, out var user) != 0);
        long now = clock.GetTimestamp();
        ulong total = kernel + user;
        var previous = _times;
        _times = (now, idle, total);
        if (previous is not { } last || total <= last.Total) return null;
        var usage = 100 * (1 - (double)(idle - last.Idle) / (total - last.Total));
        return _cpu.Add(clock.GetElapsedTime(last.At, now).TotalSeconds, Math.Clamp(usage, 0, 100));
    }

    public double? NetworkKBps()
    {
        long now = clock.GetTimestamp();
        if (_adapterScan == null || clock.GetElapsedTime(_adapterScan.Value, now).TotalSeconds >= 30)
        {
            // NCF_PHYSICAL excludes VPNs and virtual Ethernet adapters that would double-count traffic.
            using var adapters = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}");
            _physical.Clear();
            foreach (var key in adapters?.GetSubKeyNames() ?? [])
            {
                if (!int.TryParse(key, out _)) continue;
                using var entry = adapters!.OpenSubKey(key);
                if (entry?.GetValue("Characteristics") is int flags && (flags & 4) != 0 &&
                    entry.GetValue("NetCfgInstanceId") is string id) _physical.Add(id);
            }
            _adapterScan = now;
        }
        var current = new Dictionary<string, long>();
        long delta = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel ||
                !_physical.Contains(adapter.Id)) continue;
            var stats = adapter.GetIPStatistics();
            long total = stats.BytesReceived + stats.BytesSent;
            current[adapter.Id] = total;
            if (_bytes.TryGetValue(adapter.Id, out var old)) delta += Math.Max(0, total - old);
        }
        _bytes = current;
        var previous = _networkAt;
        _networkAt = now;
        if (previous == null) return null;
        var seconds = clock.GetElapsedTime(previous.Value, now).TotalSeconds;
        return _network.Add(seconds, seconds > 0 ? delta / 1024d / seconds : 0);
    }
}
