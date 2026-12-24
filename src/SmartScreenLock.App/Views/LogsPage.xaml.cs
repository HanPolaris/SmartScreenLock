using System.Windows;
using System.Windows.Controls;
using SmartScreenLock.App.ViewModels;

namespace SmartScreenLock.App.Views;

public partial class LogsPage : UserControl
{
    private MainViewModel Model => (MainViewModel)DataContext;

    public LogsPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Model.Logs.Start();
            else Model.Logs.Stop();
        };
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        var extension = ((Button)sender).Tag.ToString();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = $"事件日志 (*.{extension})|*.{extension}", FileName = $"SmartScreenLock-{DateTime.Now:yyyyMMdd}.{extension}"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Model.ExportLogs(dialog.FileName);
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "将永久清空全部事件日志，包括当前筛选之外的记录。是否继续？",
            "清空日志", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.ClearLogs();
    }
}
