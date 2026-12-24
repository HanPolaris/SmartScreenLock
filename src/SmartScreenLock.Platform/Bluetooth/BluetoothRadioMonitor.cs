using Windows.Devices.Radios;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Platform.Bluetooth;

internal sealed class BluetoothRadioMonitor(IDispatcherService dispatcher) : IDisposable
{
    private Radio[] _radios = [];
    public event Action? Changed;
    public bool? IsOn => _radios.Any(r => r.State == RadioState.On) ? true :
        _radios.Length > 0 && _radios.All(r => r.State is RadioState.Off or RadioState.Disabled) ? false : null;

    public async Task StartAsync(CancellationToken ct)
    {
        var radios = await Radio.GetRadiosAsync().AsTask(ct);
        ct.ThrowIfCancellationRequested();
        _radios = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToArray();
        foreach (var radio in _radios) radio.StateChanged += StateChanged;
    }

    private void StateChanged(Radio sender, object args) => dispatcher.Post(() =>
    {
        if (_radios.Contains(sender)) Changed?.Invoke();
    });

    public void Dispose()
    {
        foreach (var radio in _radios) radio.StateChanged -= StateChanged;
        _radios = [];
    }
}
