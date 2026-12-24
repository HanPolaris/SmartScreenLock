using System.Windows;
using System.Windows.Controls;

namespace SmartScreenLock.App.Views;

public partial class PowerRulesPage : UserControl
{
    public PowerRulesPage()
    {
        InitializeComponent();
        // Navigation can keep two pages alive. A shared radio group feeds unchecks back into the same model.
        Hard.GroupName = Soft.GroupName = Guid.NewGuid().ToString("N");
        DataContext = Application.Current.MainWindow.DataContext;
    }
}
