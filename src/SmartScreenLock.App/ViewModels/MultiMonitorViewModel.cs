using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class MonitorTile(MonitorBounds screen, int index, double scale, int x, int y) : ObservableObject
{
    public MonitorBounds Screen { get; } = screen;
    public double Left => (Screen.X - x) * scale + 3;
    public double Top => (Screen.Y - y) * scale + 3;
    public double Width => Math.Max(1, Screen.Width * scale - 6);
    public double Height => Math.Max(1, Screen.Height * scale - 6);
    public string Label
    {
        get
        {
            var suffix = Screen.DeviceName.Split("DISPLAY", StringSplitOptions.None)[^1];
            int number = int.TryParse(suffix, out int display) ? display : index;
            return $"显示器 {number}" + (Screen.IsPrimary ? " · 主屏" : " · 副屏");
        }
    }
    public string Resolution => $"{Screen.Width} × {Screen.Height}";
    public bool Selectable => !Screen.IsPrimary;
    [ObservableProperty] private bool _selected;
}

public sealed partial class MultiMonitorViewModel : ObservableObject, IDisposable
{
    private readonly IDisplayService _display;
    private readonly IOverlayManager _overlay;
    private readonly IInputHookService _input;
    private readonly PowerStateMachine _machine;
    private readonly EventLogService _log;
    [ObservableProperty] private MonitorTile[] _tiles = [];
    [ObservableProperty] private PrivacyActions _privacy = new();
    [ObservableProperty] private string _actionLabel = "副屏息屏";
    [ObservableProperty] private bool _multiple;
    [ObservableProperty] private double _canvasWidth;
    [ObservableProperty] private double _canvasHeight;
    [ObservableProperty] private string _hint = "";

    public MultiMonitorViewModel(IDisplayService display, IOverlayManager overlay, IInputHookService input,
        PowerStateMachine machine, EventLogService log)
    {
        (_display, _overlay, _input, _machine, _log) = (display, overlay, input, machine, log);
        display.Changed += Reload;
        overlay.SecondaryChanged += SecondaryChanged;
        input.SecondaryMonitorToggleTriggered += Toggle;
    }

    public void Reset()
    {
        Privacy = _machine.Config.ActiveProfile.PrivacyActions with { };
        _overlay.HideSecondary();
        Reload();
    }

    private void Reload()
    {
        var screens = _display.Enumerate().OrderBy(s => s.DeviceName).ToArray();
        var selected = _machine.Config.MultiMonitor.SelectSecondary(screens);
        var x = screens.Min(s => s.X);
        var y = screens.Min(s => s.Y);
        var width = screens.Max(s => s.X + s.Width) - x;
        var height = screens.Max(s => s.Y + s.Height) - y;
        double scale = Math.Min(590d / width, 190d / height);
        CanvasWidth = width * scale;
        CanvasHeight = height * scale;
        Tiles = screens.Select((s, i) => new MonitorTile(s, i + 1, scale, x, y)
            { Selected = selected.Contains(s) }).ToArray();
        Multiple = screens.Length >= 2;
        _input.SecondaryToggleEnabled = selected.Length > 0;
        Hint = !Multiple ? "仅检测到一台显示器" : selected.Length == 0 ? "选择副屏后请点击“保存并应用”" :
            $"已选择 {selected.Length} 台副屏 · {_machine.Config.Hotkeys.SecondaryMonitorToggle}";
        ToggleCommand.NotifyCanExecuteChanged();
    }

    public MultiMonitorConfig Read()
    {
        var names = _machine.Config.MultiMonitor.SecondaryMonitorDeviceNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in Tiles.Where(t => t.Selectable))
        {
            if (tile.Selected) names.Add(tile.Screen.DeviceName);
            else names.Remove(tile.Screen.DeviceName);
        }
        return _machine.Config.MultiMonitor with { SecondaryMonitorDeviceNames = [.. names] };
    }

    private bool CanToggle() => Multiple && _input.SecondaryToggleEnabled &&
        _machine.State is PowerState.Active or PowerState.KeepAwake;

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private void Toggle()
    {
        if (CanToggle()) _overlay.ToggleSecondary(_machine.Config.MultiMonitor);
    }

    private void SecondaryChanged()
    {
        ActionLabel = _overlay.SecondaryActive ? "点亮副屏" : "副屏息屏";
        _log.Write("副屏", "独立黑幕", _overlay.SecondaryActive ? "开启" : "关闭");
    }

    public void Dispose()
    {
        _display.Changed -= Reload;
        _overlay.SecondaryChanged -= SecondaryChanged;
        _input.SecondaryMonitorToggleTriggered -= Toggle;
    }
}
