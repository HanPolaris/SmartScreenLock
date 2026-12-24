using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using SmartScreenLock.App.Overlays;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.Services;

internal sealed class OverlayManager : IOverlayManager, IDisposable
{
    private readonly List<BlackoutOverlayWindow> _windows = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly IDisplayService _display;
    private Cursor? _cursor;
    private string? _wakeKey;
    private MultiMonitorConfig? _secondary;
    public bool SecondaryActive => _secondary != null;
    public event Action? SecondaryChanged;

    public OverlayManager(IDisplayService display)
    {
        _display = display;
        _display.Changed += Refresh;
        _timer.Tick += (_, _) =>
        {
            foreach (var window in _windows) _display.Raise(new WindowInteropHelper(window).Handle);
        };
    }

    public void ToggleSecondary(MultiMonitorConfig selection)
    {
        if (_wakeKey != null) return;
        if (SecondaryActive) { HideSecondary(); return; }
        _secondary = selection;
        Refresh();
        if (SecondaryActive) SecondaryChanged?.Invoke();
    }

    public void HideSecondary()
    {
        if (!SecondaryActive) return;
        _secondary = null;
        if (_wakeKey == null) CloseWindows();
        SecondaryChanged?.Invoke();
    }

    public void Show(string wakeKey)
    {
        _cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.None;
        _wakeKey = wakeKey;
        Refresh();
    }

    private void Refresh()
    {
        if (_wakeKey == null && _secondary == null) return;
        var screens = _display.Enumerate();
        var targets = _wakeKey != null ? screens : _secondary!.SelectSecondary(screens);
        if (targets.Count == 0) { HideSecondary(); return; }

        var old = _windows.ToArray();
        foreach (var bounds in targets)
        {
            var window = new BlackoutOverlayWindow(_wakeKey);
            if (_wakeKey == null)
                window.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) HideSecondary(); };
            _windows.Add(window);
            window.Show();
            _display.Cover(new WindowInteropHelper(window).Handle, bounds);
        }
        foreach (var window in old)
        {
            _windows.Remove(window);
            window.Close();
        }
        _timer.Start();
    }

    public void ShowHint()
    {
        if (_wakeKey != null)
            foreach (var window in _windows) window.FlashHint();
    }

    private void CloseWindows()
    {
        _timer.Stop();
        foreach (var window in _windows) window.Close();
        _windows.Clear();
    }

    public void Hide()
    {
        if (_wakeKey != null && Mouse.OverrideCursor == Cursors.None) Mouse.OverrideCursor = _cursor;
        _wakeKey = null;
        if (SecondaryActive) Refresh();
        else CloseWindows();
    }

    public void Dispose()
    {
        _display.Changed -= Refresh;
        HideSecondary();
        Hide();
    }
}
