using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using SmartScreenLock.App.Services;
using SmartScreenLock.App.Overlays;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.App.Tray;
using SmartScreenLock.App.Views;
using SmartScreenLock.App.ViewModels;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;
using SmartScreenLock.Platform;
using SmartScreenLock.Platform.Input;
using SmartScreenLock.Platform.Automation;
using SmartScreenLock.Platform.Exemptions;
using SmartScreenLock.Platform.Bluetooth;
using SmartScreenLock.Platform.Power;
using SmartScreenLock.Platform.Startup;

namespace SmartScreenLock.App;

public partial class App : Application
{
    private const string Instance = @"Local\SmartScreenLock_SingleInstance";
    private readonly EventWaitHandle _activate = new(false, EventResetMode.AutoReset, Instance + "_Show");
    private Mutex? _mutex;
    private RegisteredWaitHandle? _wait;
    private ServiceProvider? _services;
    private bool _stopped, _exit, _notified;
    private EventLogService? _log;
    private PowerStateMachine? _machine;
    private GraceCountdownWindow? _countdown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(false, Instance, out bool first);
        if (!first && e.Args.Contains("--restart"))
        {
            for (int i = 0; !first && i < 100; i++)
            {
                _mutex.Dispose();
                Thread.Sleep(50);
                _mutex = new Mutex(false, Instance, out first);
            }
        }
        if (!first)
        {
            _activate.Set();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Stop(args.Exception);
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            try
            {
                Dispatcher.Invoke(() => Stop(args.ExceptionObject as Exception),
                    DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException ex) { Trace.TraceError(ex.ToString()); }
        };

        var dispatcher = new WpfDispatcherService(Dispatcher);
        var services = new ServiceCollection();
        services.AddSingleton<IDispatcherService>(dispatcher);
        var store = new ConfigService(System.IO.Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory);
        var config = store.Load();
        _log = new EventLogService(store.DirectoryPath, config.General.LogRetentionDays, TimeProvider.System);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(store);
        services.AddSingleton(config);
        services.AddSingleton(_log);
        services.AddSingleton<IStartupService, StartupService>();
        services.AddSingleton<IWifiSsidMonitor, WifiSsidMonitor>();
        services.AddSingleton<IPowerService, PowerService>();
        services.AddSingleton<IInputHookService, LowLevelInputHookService>();
        services.AddSingleton<IDisplayService, DisplayTopologyService>();
        services.AddSingleton<IOverlayManager, OverlayManager>();
        services.AddSingleton<IScreenService, ScreenService>();
        services.AddSingleton<FullscreenDetector>();
        services.AddSingleton<MediaCaptureDetector>();
        services.AddSingleton<SystemLoadMonitor>();
        services.AddSingleton<IProcessMonitor, ProcessMonitor>();
        services.AddSingleton<IExemptionEvaluator, ExemptionEvaluator>();
        services.AddSingleton<IVolumeService, CoreAudioVolumeService>();
        services.AddSingleton<IMediaTransportService, MediaTransportService>();
        services.AddSingleton<PrivacyController>();
        services.AddSingleton<PowerStateMachine>();
        services.AddSingleton<IBluetoothMonitor, DualModeBluetoothMonitor>();
        services.AddSingleton<BluetoothLockCoordinator>();
        services.AddSingleton<BluetoothViewModel>();
        services.AddSingleton<ExemptionsViewModel>();
        services.AddSingleton<MultiMonitorViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<TrayIconManager>();
        _services = services.BuildServiceProvider();
        _machine = _services.GetRequiredService<PowerStateMachine>();
        var tray = _services.GetRequiredService<TrayIconManager>();
        void ExitApp() { _exit = true; Shutdown(); }
        tray.Start(ShowMain, ExitApp);
        var model = _services.GetRequiredService<MainViewModel>();
        model.Restarting += ExitApp;
        model.Bluetooth.Updated += () =>
        {
            if (model.Bluetooth.ShowOverlay && _countdown == null)
            {
                _countdown = new(model.Bluetooth, _services.GetRequiredService<IDisplayService>());
                _countdown.Show();
            }
            else if (!model.Bluetooth.ShowOverlay && _countdown != null)
            {
                _countdown.Close();
                _countdown = null;
            }
        };
        _wait = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) =>
            dispatcher.Post(ShowMain), null, Timeout.Infinite, false);
        if (e.Args.Contains("--restart") || !config.General.StartMinimizedToTray && !e.Args.Contains("--minimized")) ShowMain();
    }

    private void CreateMainWindow()
    {
        // Keep the full WPF UI dictionaries out of a tray-only startup.
        Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Light });
        Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        MainWindow = ActivatorUtilities.CreateInstance<MainWindow>(_services!);
        MainWindow.Closing += (_, args) =>
        {
            if (_exit || _stopped || Dispatcher.HasShutdownStarted) return;
            args.Cancel = true;
            MainWindow.Hide();
            if (!_notified) _services!.GetRequiredService<TrayIconManager>().NotifyHidden();
            _notified = true;
        };
    }

    private void ShowMain()
    {
        if (_stopped) return;
        if (MainWindow is not Views.MainWindow) CreateMainWindow();
        MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    private void Stop(Exception? error = null)
    {
        if (_stopped) return;
        _stopped = true;
        _wait?.Unregister(null);
        try { _machine?.Dispose(); }
        catch (Exception ex) { _log?.Write("异常", "释放电源与输入", ex.ToString()); }
        try { _services?.Dispose(); }
        catch (Exception ex) { _log?.Write("异常", "清理", ex.ToString()); }
        if (error != null)
        {
            Trace.TraceError(error.ToString());
            _log?.Write("异常", "应用", error.ToString());
            MessageBox.Show("已停止电源托管。\n" + error.GetBaseException().Message, "智能息屏",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else _log?.Write("退出", "应用", "已释放电源托管与输入钩子");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Stop();
        _activate.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
