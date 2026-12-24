using System.Windows;
using System.Windows.Controls;

namespace SmartScreenLock.App.Views;

public partial class ExemptionsPage : UserControl
{
    public ExemptionsPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
    }
}
