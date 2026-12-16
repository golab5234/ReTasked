using System.Windows;
using System.Windows.Threading;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Platform.Input;
using ReTasked.Smoke;
using ReTasked.Themes;
using ReTasked.Tray;

namespace ReTasked;

public partial class App : Application
{
    private TrayHost? _tray;
    private HookThread? _hooks;
    private SmokeRunner? _smoke;
    private MacroSession? _session;
    private DispatcherTimer? _heartbeat;

    protected override void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnStartup(e);
        var smokeFolder = SmokeRunner.ParseFolder(e.Args);
        _smoke = smokeFolder is null ? null : new SmokeRunner(smokeFolder);
        if (_smoke is not null)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                args.Handled = true;
                _smoke.Fail(args.Exception);
            };
        }

        try
        {
            ThemeService.Apply(Resources, AppTheme.Dark);
            var window = new MainWindow();
            MainWindow = window;
            window.Closed += (_, _) => Shutdown();
            window.Show();

            _tray = new TrayHost();
            var trayCreated = _tray.Create(Resources, Loc.Get("Tray.Tooltip"));
            _tray.ShowRequested += (_, _) => ShowMainWindow();
            _tray.ExitRequested += (_, _) => Shutdown();
            if (!trayCreated)
            {
                _smoke?.Error("the notification-area icon was not created");
            }

            _hooks = new HookThread();
            var hooksInstalled = _hooks.Start(TimeSpan.FromSeconds(2));
            if (!hooksInstalled)
            {
                _smoke?.Error("the low-level hooks were not installed (Win32 error " + _hooks.LastError + ")");
            }

            _session = new MacroSession(_hooks);
            if (!_session.Start())
            {
                _smoke?.Error("the Raw Input receiver or the hotkey window did not start");
            }

            window.Attach(_session);
            _heartbeat = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => _session.Heartbeat(), Dispatcher);
            _heartbeat.Start();
            if (TimingBaseline.Parse(e.Args) is { } timing)
            {
                TimingBaseline.Run(window, timing.Seconds, timing.State, timing.File, Shutdown);
                return;
            }

            _smoke?.Run(window, trayCreated, hooksInstalled);
        }
        catch (Exception ex) when (_smoke is not null)
        {
            _smoke.Fail(ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _heartbeat?.Stop();
        _session?.Dispose();
        _hooks?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }

    private void ShowMainWindow()
    {
        if (MainWindow is { } w)
        {
            w.Show();
            if (w.WindowState == WindowState.Minimized)
            {
                w.WindowState = WindowState.Normal;
            }

            w.Activate();
        }
    }
}
