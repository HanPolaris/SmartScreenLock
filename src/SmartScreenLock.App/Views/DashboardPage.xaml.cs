using System.Windows;
using System.Windows.Controls;

namespace SmartScreenLock.App.Views;

public partial class DashboardPage : UserControl
{
    public DashboardPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
    }
}
