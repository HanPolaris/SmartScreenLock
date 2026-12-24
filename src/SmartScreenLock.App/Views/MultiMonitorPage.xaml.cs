using System.Windows;
using System.Windows.Controls;

namespace SmartScreenLock.App.Views;

public partial class MultiMonitorPage : UserControl
{
    public MultiMonitorPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
    }
}
