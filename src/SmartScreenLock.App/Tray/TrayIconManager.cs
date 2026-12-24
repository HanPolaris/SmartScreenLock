using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using SmartScreenLock.App.ViewModels;

namespace SmartScreenLock.App.Tray;

internal sealed class TrayIconManager : IDisposable
{
    private readonly TaskbarIcon _icon = new();
    private readonly MainViewModel _model;
    private readonly MenuItem _off = new() { Header = "立即息屏" };
    private readonly MenuItem _secondary = new();
    private readonly MenuItem _coffee = new() { Header = "咖啡模式" };
    private readonly MenuItem _profiles = new() { Header = "切换情景" };
    private readonly MenuItem _bluetooth = new() { Header = "蓝牙离开锁屏" };
    private readonly MenuItem _cancel = new() { Header = "取消本次锁屏" };
    private readonly MenuItem _toggle = new();
    private string? _state;

    public TrayIconManager(MainViewModel model)
    {
        _model = model;
        _off.Command = model.QuickOffCommand;
        _secondary.Command = model.Monitors.ToggleCommand;
        _bluetooth.Command = model.ToggleBluetoothCommand;
        _cancel.Command = model.Bluetooth.CancelCommand;
        _toggle.Command = model.TogglePolicyCommand;
        foreach (var (label, minutes) in new[] { ("关闭", 0), ("30 分钟", 30), ("1 小时", 60), ("2 小时", 120), ("直到手动关闭", -1) })
            _coffee.Items.Add(Item(label, () => model.SetCoffee(minutes)));
        _profiles.SubmenuOpened += (_, _) => RefreshProfiles();
        RefreshProfiles();
    }

    private void RefreshProfiles()
    {
        _profiles.Items.Clear();
        foreach (var profile in _model.Config.Profiles)
        {
            var item = Item(profile.Name, () => _model.SelectManual(profile.Id));
            item.IsChecked = profile.Id == _model.ProfileId;
            _profiles.Items.Add(item);
        }
        _profiles.Items.Add(new Separator());
        _profiles.Items.Add(Item("恢复自动", () => _model.ResumeAutomaticCommand.Execute(null)));
    }

    public void Start(Action open, Action exit)
    {
        var menu = new ContextMenu();
        menu.Items.Add(_off);
        menu.Items.Add(_secondary);
        menu.Items.Add(_bluetooth);
        menu.Items.Add(_cancel);
        menu.Items.Add(_coffee);
        menu.Items.Add(_profiles);
        menu.Items.Add(_toggle);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("打开主界面", open));
        menu.Items.Add(Item("彻底退出软件", exit));
        _icon.ContextMenu = menu;
        _icon.DoubleClickCommand = new RelayCommand(open);
        _model.Updated += Refresh;
        Refresh();
        _icon.ForceCreate();
    }

    private static MenuItem Item(string title, Action action) => new() { Header = title, Command = new RelayCommand(action) };

    private void Refresh()
    {
        var config = _model.Config;
        _off.IsEnabled = _coffee.IsEnabled = config.Enabled;
        _off.InputGestureText = config.Hotkeys.QuickScreenOff.ToString();
        _secondary.Header = _model.Monitors.ActionLabel;
        _secondary.InputGestureText = config.Hotkeys.SecondaryMonitorToggle.ToString();
        _secondary.Visibility = _model.Monitors.Multiple ? Visibility.Visible : Visibility.Collapsed;
        _bluetooth.IsChecked = _model.BluetoothEnabled;
        _cancel.Visibility = _model.Bluetooth.Counting ? Visibility.Visible : Visibility.Collapsed;
        _toggle.Header = config.Enabled ? "暂停电源托管" : "恢复电源托管";
        _profiles.IsEnabled = !_model.Coffee;
        _icon.ToolTipText = $"智能息屏 | {config.ActiveProfile.Name} | {_model.Countdown} | 蓝牙锁屏 {(_model.BluetoothEnabled ? "开" : "关")}";
        var state = !config.Enabled ? "Paused" : _model.Coffee ? "Coffee" : "Active";
        if (_state == state) return;
        _state = state;
        _icon.IconSource = new BitmapImage(new Uri($"pack://application:,,,/SmartScreenLock.App;component/Tray/{state}.ico"));
    }

    public void NotifyHidden() => _icon.ShowNotification("智能息屏仍在运行", "双击托盘图标重新打开，右键可彻底退出。");

    public void Dispose()
    {
        _model.Updated -= Refresh;
        _icon.Dispose();
    }
}
