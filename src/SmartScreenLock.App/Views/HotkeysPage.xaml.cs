using System.Windows;
using System.Windows.Controls;

namespace SmartScreenLock.App.Views;

public partial class HotkeysPage : UserControl
{
    public HotkeysPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
    }
}
