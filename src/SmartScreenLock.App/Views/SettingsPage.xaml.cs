using System.Windows;
using System.Windows.Controls;
using SmartScreenLock.App.ViewModels;

namespace SmartScreenLock.App.Views;

public partial class SettingsPage : UserControl
{
    private MainViewModel Model => (MainViewModel)DataContext;

    public SettingsPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;

    }

    private const string Filter = "智能息屏配置 (*.json)|*.json";

    private void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = Filter, FileName = "SmartScreenLock-config.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Model.ExportConfig(dialog.FileName);
    }

    private void Import(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Filter };
        var owner = Window.GetWindow(this);
        if (dialog.ShowDialog(owner) == true && MessageBox.Show(owner, "校验通过后将替换当前配置并立即应用，是否继续？",
            "导入配置", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.ImportConfig(dialog.FileName);
    }
}
