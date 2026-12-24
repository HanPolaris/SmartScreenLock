using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.Models;
using static SmartScreenLock.Platform.Native.NativeMethods;
using Gesture = SmartScreenLock.Core.Services.KeyGesture;

namespace SmartScreenLock.Platform.Input;

public sealed class LowLevelInputHookService : IInputHookService
{
    private readonly Hook _keyboard, _mouse;
    private readonly DesktopEvent _desktopChanged;
    private nint _desktopHandle;
    private readonly HotkeyMatcher _matcher = new();
    private readonly IDispatcherService _dispatcher;
    private readonly EventLogService _log;
    private readonly DispatcherTimer _safety = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(100) };
    private nint _keyboardHandle, _mouseHandle;
    private long _nextReport;
    private long? _fallbackEsc;
    private int _generation;
    private bool _pending;

    public bool SecondaryToggleEnabled
    {
        get => _matcher.SecondaryEnabled;
        set => _matcher.SecondaryEnabled = value;
    }
    public event Action? SecondaryMonitorToggleTriggered;
    public event Action? QuickScreenOffTriggered;
    public event Action? WakeKeyTriggered;
    public event Action? EmergencyEscapeTriggered;
    public event Action? NonWakeInputBlocked;
    public event Action? HintRequested;
    public bool Recording { get; set; }

    public LowLevelInputHookService(IDispatcherService dispatcher, EventLogService log)
    {
        _dispatcher = dispatcher;
        _log = log;
        _keyboard = (code, message, data) => Process(code, message, data, true);
        _mouse = (code, message, data) => Process(code, message, data, false);
        _desktopChanged = (handle, _, _, _, _, _, _) => _dispatcher.Post(() =>
        {
            if (handle == _desktopHandle && _matcher.Intercepting) Escape();
        });
        _safety.Tick += (_, _) => CheckEscape();
    }

    public static Gesture Resolve(HotkeyBinding binding) => Gesture.From(binding, name =>
        Enum.TryParse<Key>(name, true, out var key) && Enum.IsDefined(key) ? KeyInterop.VirtualKeyFromKey(key) : 0);

    public void Start(Hotkeys hotkeys)
    {
        _matcher.Secondary = hotkeys.SecondaryMonitorToggle.Enabled ? Resolve(hotkeys.SecondaryMonitorToggle) : null;
        _matcher.Quick = Resolve(hotkeys.QuickScreenOff);
        _matcher.Wake = hotkeys.WakeKey.Enabled ? Resolve(hotkeys.WakeKey) : null;
        if (_matcher.Secondary?.Validate() != null || _matcher.Quick.Validate() is not null || _matcher.Wake?.Validate() != null)
            throw new InvalidDataException("快捷键无效，请检查配置");
        if (_keyboardHandle == 0)
        {
            _keyboardHandle = InstallHook(13, _keyboard, GetModuleHandle(0), 0);
            Check(_keyboardHandle != 0);
        }
    }

    public void SetInterceptMode(bool active)
    {
        _generation++;
        _pending = false;
        _fallbackEsc = null;
        _matcher.Reset(active, Environment.TickCount64);
        if (active)
        {
            if (_keyboardHandle == 0) throw new InvalidOperationException("键盘钩子未就绪");
            // Ctrl+Alt+Del bypasses keyboard hooks. Leave even if the desktop switches back between ticks.
            const uint desktopSwitch = 0x0020;
            _desktopHandle = SetWinEventHook(desktopSwitch, desktopSwitch, 0, _desktopChanged, 0, 0, 0);
            Check(_desktopHandle != 0);
            _mouseHandle = InstallHook(14, _mouse, GetModuleHandle(0), 0);
            Check(_mouseHandle != 0);
            _safety.Start();
        }
        else
        {
            _safety.Stop();
            Remove(ref _mouseHandle);
            if (_desktopHandle != 0 && UnhookWinEvent(_desktopHandle) == 0)
                _log.Write("异常", "卸载桌面监听", new Win32Exception(Marshal.GetLastWin32Error()).Message);
            _desktopHandle = 0;
        }
    }

    private void CheckEscape()
    {
        var now = Environment.TickCount64;
        if (GetAsyncKeyState(27) < 0) _fallbackEsc ??= now;
        else _fallbackEsc = null;
        if (_matcher.EscapeDue(now) || now - _fallbackEsc >= 3000)
            Escape();
    }

    private void Escape()
    {
        Stop();
        EmergencyEscapeTriggered?.Invoke();
    }

    private nint Process(int code, nint message, nint data, bool keyboard)
    {
        if (code < 0 || (Marshal.ReadInt32(data, keyboard ? 8 : 12) & (keyboard ? 16 : 1)) != 0)
            return CallNextHookEx(0, code, message, data);

        var now = Environment.TickCount64;
        var action = keyboard
            ? _matcher.Key(Marshal.ReadInt32(data), message is 0x100 or 0x104, now)
            : _matcher.Mouse(now);
        if (action == InputAction.Pass || (Recording && !_matcher.Intercepting))
            return CallNextHookEx(0, code, message, data);
        if (action == InputAction.BlockSilent)
            return 1;

        if (!_pending && (action != InputAction.Block || now >= _nextReport))
        {
            if (action is InputAction.Wake or InputAction.QuickOff or InputAction.ToggleSecondary or InputAction.Escape) _pending = true;
            _nextReport = now + 100;
            var generation = _generation;
            _dispatcher.Post(() =>
            {
                if (generation != _generation) return;
                _pending = false;
                switch (action)
                {
                    case InputAction.ToggleSecondary: SecondaryMonitorToggleTriggered?.Invoke(); break;
                    case InputAction.QuickOff: QuickScreenOffTriggered?.Invoke(); break;
                    case InputAction.Escape: Escape(); break;
                    case InputAction.Wake: WakeKeyTriggered?.Invoke(); break;
                    default:
                        if (action == InputAction.Hint) HintRequested?.Invoke();
                        NonWakeInputBlocked?.Invoke();
                        break;
                }
            });
        }
        return 1;
    }

    private void Remove(ref nint hook)
    {
        if (hook != 0 && UnhookWindowsHookEx(hook) == 0)
            _log.Write("异常", "卸载钩子", new Win32Exception(Marshal.GetLastWin32Error()).Message);
        hook = 0;
    }

    public void Stop()
    {
        SetInterceptMode(false);
        Remove(ref _keyboardHandle);
    }

    public void Dispose() => Stop();
}
