using System.Windows;
using System.Windows.Controls;
using SmartScreenLock.App.ViewModels;

namespace SmartScreenLock.App.Views;

public partial class BluetoothPage : UserControl
{
    public BluetoothPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
    }

    private void Scan(object sender, RoutedEventArgs e)
    {
        var dialog = new DeviceDiscoveryWindow(((MainViewModel)DataContext).Bluetooth) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
    }
}
