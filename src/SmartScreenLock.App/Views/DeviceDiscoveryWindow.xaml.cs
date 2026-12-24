using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SmartScreenLock.App.ViewModels;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.Views;

public partial class DeviceDiscoveryWindow : Window
{
    private readonly BluetoothViewModel _model;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? _feedback;

    public DeviceDiscoveryWindow(BluetoothViewModel model)
    {
        InitializeComponent();
        _model = model;
        Loaded += (_, _) =>
        {
            model.SetDiscovery(true);
            Refresh();
            _timer.Start();
        };
        _timer.Tick += (_, _) => Refresh();
        Closed += (_, _) =>
        {
            _timer.Stop();
            model.SetDiscovery(false);
        };
    }

    private void Refresh()
    {
        var list = _model.Discover();
        Paired.ItemsSource = list.Where(d => d.Paired);
        Nearby.ItemsSource = list.Where(d => !d.Paired);
        Status.Text = !_model.RadioOn ? _model.RadioStatus : _feedback ?? $"正在扫描 · 已发现 {list.Count} 台设备";
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        if (!_model.RadioOn) return;
        var info = (BluetoothDeviceInfo)((Button)sender).DataContext;
        _feedback = _model.Add(info) ? "已加入列表，请在蓝牙页保存并应用。" : "这台设备已在列表中。";
        Status.Text = _feedback;
    }
}
