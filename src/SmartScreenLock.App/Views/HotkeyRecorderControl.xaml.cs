using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SmartScreenLock.App.ViewModels;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.Views;

public partial class HotkeyRecorderControl : UserControl
{
    public static readonly DependencyProperty BindingValueProperty = DependencyProperty.Register(
        nameof(BindingValue), typeof(HotkeyBinding), typeof(HotkeyRecorderControl),
        new PropertyMetadata(null, (sender, _) => ((HotkeyRecorderControl)sender).Display()));

    public HotkeyBinding BindingValue
    {
        get => (HotkeyBinding)GetValue(BindingValueProperty);
        set => SetValue(BindingValueProperty, value);
    }

    private bool _listening;
    private Key _modifier;

    public HotkeyRecorderControl() => InitializeComponent();

    private void Display()
    {
        if (BindingValue == null) return;
        Capture.Content = BindingValue.ToString();
        DoubleTap.IsChecked = BindingValue.TriggerType == TriggerType.DoubleTap;
        DoubleTap.IsEnabled = BindingValue.Modifiers.Length == 0;
    }

    private void ChangeType(object sender, RoutedEventArgs args) =>
        SetCurrentValue(BindingValueProperty, BindingValue with
            { TriggerType = DoubleTap.IsChecked == true ? TriggerType.DoubleTap : TriggerType.SingleKey });

    private void BeginCapture(object sender, RoutedEventArgs args)
    {
        _modifier = Key.None;
        Capture.Focus();
        _listening = ((MainViewModel)DataContext).Input.Recording = true;
        Capture.Content = "请按下目标按键…";
    }

    private void CancelCapture(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (_listening) Finish();
    }

    private void Finish()
    {
        _listening = ((MainViewModel)DataContext).Input.Recording = false;
        Display();
    }

    private void RecordDown(object sender, KeyEventArgs e)
    {
        if (!_listening) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            _modifier = key;
            Capture.Content = Keyboard.Modifiers + " + …";
            return;
        }
        List<Modifier> mods = [];
        var held = Keyboard.Modifiers;
        if (held.HasFlag(ModifierKeys.Control)) mods.Add(Modifier.Control);
        if (held.HasFlag(ModifierKeys.Alt)) mods.Add(Modifier.Alt);
        if (held.HasFlag(ModifierKeys.Shift)) mods.Add(Modifier.Shift);
        if (held.HasFlag(ModifierKeys.Windows)) mods.Add(Modifier.Win);
        Record(key, [..mods]);
    }

    private void RecordUp(object sender, KeyEventArgs e)
    {
        if (!_listening || _modifier == Key.None || _modifier != (e.Key == Key.System ? e.SystemKey : e.Key)) return;
        e.Handled = true;
        Record(_modifier, []);
    }

    private void Record(Key key, Modifier[] mods)
    {
        var type = mods.Length > 0 ? TriggerType.Combination :
            DoubleTap.IsChecked == true ? TriggerType.DoubleTap : TriggerType.SingleKey;
        SetCurrentValue(BindingValueProperty, new HotkeyBinding(type, mods, key.ToString()));
        Finish();
    }
}
