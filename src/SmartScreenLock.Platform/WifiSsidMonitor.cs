using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Text;
using SmartScreenLock.Core.Interfaces;
using static SmartScreenLock.Platform.Native.NativeMethods;

namespace SmartScreenLock.Platform;

public sealed class WifiSsidMonitor : IWifiSsidMonitor
{
    private readonly IDispatcherService _dispatcher;
    private readonly Timer _timer;
    private int _version;
    private volatile bool _disposed;
    public event Action<WifiStatus>? Changed;

    public WifiSsidMonitor(IDispatcherService dispatcher)
    {
        _dispatcher = dispatcher;
        _timer = new Timer(Query);
        NetworkChange.NetworkAddressChanged += NetworkChanged;
    }

    public void Refresh() => Schedule(0);
    private void NetworkChanged(object? sender, EventArgs e)
    {
        if (Volatile.Read(ref _version) > 0) Schedule(1000);
    }

    private void Schedule(int delay)
    {
        Interlocked.Increment(ref _version);
        lock (_timer) if (!_disposed) _timer.Change(delay, Timeout.Infinite);
    }

    private void Query(object? state)
    {
        var version = Volatile.Read(ref _version);
        WifiStatus status;
        try { status = Read(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or Win32Exception)
        {
            status = new(null, "无法获取 Wi-Fi · " + ex.Message);
        }
        _dispatcher.Post(() =>
        {
            if (!_disposed && version == Volatile.Read(ref _version)) Changed?.Invoke(status);
        });
    }

    private static WifiStatus Error(uint code) => new(null, code switch
    {
        5 => "无法读取 Wi-Fi。请在 Windows 设置 → 隐私和安全性 → 位置中开启位置服务，并允许桌面应用访问。",
        1062 => "Windows 无线局域网服务未启动",
        _ => "无法读取 Wi-Fi · " + new Win32Exception((int)code).Message
    });

    private static unsafe WifiStatus Read()
    {
        var error = WlanOpenHandle(2, 0, out _, out var handle);
        if (error != 0) return Error(error);
        try
        {
            error = WlanEnumInterfaces(handle, 0, out var list);
            if (error != 0) return Error(error);
            try
            {
                var count = *(uint*)list;
                var adapters = (WlanInterfaceInfo*)(list + 2 * sizeof(uint));
                for (int i = 0; i < count; i++)
                {
                    if (adapters[i].State != 1) continue;
                    const int currentConnection = 7;
                    error = WlanQueryInterface(handle, in adapters[i].Id, currentConnection, 0, out var size, out var data, 0);
                    if (error != 0) continue;
                    try
                    {
                        var connection = (ConnectionPrefix*)data;
                        if (size < sizeof(ConnectionPrefix) || connection->Length is 0 or > 32) continue;
                        var ssid = Encoding.UTF8.GetString(connection->Ssid, (int)connection->Length);
                        return new(ssid, ssid);
                    }
                    finally { WlanFreeMemory(data); }
                }
                return error == 0 ? new(null, "未连接 Wi-Fi") : Error(error);
            }
            finally { WlanFreeMemory(list); }
        }
        finally { WlanCloseHandle(handle, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        NetworkChange.NetworkAddressChanged -= NetworkChanged;
        lock (_timer) _timer.Dispose();
    }
}
