using System.Windows;
using SmartScreenLock.App.ViewModels;
using SmartScreenLock.Core.Models;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace SmartScreenLock.App.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        model.ThemeChanged += ApplyTheme;
        ApplyTheme(model.Config.General.Theme);
        Loaded += FirstLoad;
    }

    private bool _watchingTheme;

    private void ApplyTheme(ThemeMode mode)
    {
        if (_watchingTheme) SystemThemeWatcher.UnWatch(this);
        _watchingTheme = mode == ThemeMode.System;
        if (_watchingTheme)
        {
            ApplicationThemeManager.Apply(ApplicationThemeManager.IsSystemHighContrast() ? ApplicationTheme.HighContrast :
                ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.Glow or SystemTheme.CapturedMotion
                    ? ApplicationTheme.Dark : ApplicationTheme.Light);
            SystemThemeWatcher.Watch(this);
        }
        else ApplicationThemeManager.Apply(mode == ThemeMode.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
    }

    private void FirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoad;
        Nav.Navigate(typeof(DashboardPage));
    }
}
