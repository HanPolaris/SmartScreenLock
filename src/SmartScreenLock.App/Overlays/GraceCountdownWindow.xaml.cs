using System.Windows;
using System.Windows.Interop;
using SmartScreenLock.App.ViewModels;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.App.Overlays;

public partial class GraceCountdownWindow : Window
{
    public GraceCountdownWindow(BluetoothViewModel model, IDisplayService display)
    {
        InitializeComponent();
        DataContext = model;
        SourceInitialized += (_, _) => display.PreventActivation(new WindowInteropHelper(this).Handle);
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 18;
        Top = area.Bottom - Height - 18;
    }
}
