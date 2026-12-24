using System.Windows;
using System.Windows.Controls;
using SmartScreenLock.App.ViewModels;

namespace SmartScreenLock.App.Views;

public partial class ProfilesPage : UserControl
{
    private MainViewModel Model => (MainViewModel)DataContext;

    public ProfilesPage()
    {
        InitializeComponent();
        DataContext = Application.Current.MainWindow.DataContext;
        Loaded += (_, _) => Model.RefreshWifiCommand.Execute(null);
    }

    private void ConfirmDelete(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "删除所选情景及其电源和隐私策略？", "删除情景",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.DeleteProfileCommand.Execute(null);
    }
}
