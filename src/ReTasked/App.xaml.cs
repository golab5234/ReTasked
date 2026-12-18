using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using ReTasked.Diagnostics;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Platform.Elevation;
using ReTasked.Platform.Input;
using ReTasked.Shell;
using ReTasked.Smoke;
using ReTasked.Storage;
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
    private SingleInstance? _instance;
    private AppPaths _paths = AppPaths.Current();
    private AppSettings _settings = new();
    private RecordingKeeper? _keeper;
    private RecordingHistory? _history;
    private DiagnosticsWindow? _diagnostics;
    private Library.LibraryWindow? _library;
    private bool _helperStarting;

    private MainWindow? Shell => MainWindow as MainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnStartup(e);
        var smokeFolder = SmokeRunner.ParseFolder(e.Args);
        var timing = TimingBaseline.Parse(e.Args);
        _smoke = smokeFolder is null ? null : new SmokeRunner(smokeFolder);
        if (smokeFolder is not null)
        {
            // A smoke run never touches the user's settings, drafts or history.
            _paths = new AppPaths(Path.Combine(Path.GetFullPath(smokeFolder), "local"), Path.Combine(Path.GetFullPath(smokeFolder), "macros"));
        }
        var files = e.Args.Where(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a)).ToArray();
        if (_smoke is not null)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                args.Handled = true;
                _smoke.Fail(args.Exception);
            };
        }
        else if (timing is null)
        {
            _instance = new SingleInstance();
            if (!_instance.IsFirst)
            {
                // A second start hands its files to the running instance (an empty list just brings it to the front) and exits.
                _instance.SendToFirst(files.Length > 0 ? files : ["--show"], TimeSpan.FromSeconds(3));
                Shutdown(0);
                return;
            }

            new ErrorHandling(_paths.Logs).Install(this);
        }

        try
        {
            Start(files, timing);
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
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void Start(string[] files, (int Seconds, string State, string File)? timing)
    {
        ThemeService.Apply(Resources, SystemParameters.HighContrast ? AppTheme.HighContrast : AppTheme.Dark);
        // Every window gets a dark title bar in the dark theme (set when it loads; the bar has no title bar).
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w && new System.Windows.Interop.WindowInteropHelper(w).Handle is var h && h != 0)
            {
                ReTasked.Platform.Shell.BarNative.SetDarkTitleBar(h, ThemeService.Current == AppTheme.Dark);
            }
        }));
        _settings = AppSettings.Load(_paths.Settings);
        var draft = new DraftStore(_paths.Drafts);
        _history = new RecordingHistory(_paths.History);
        _keeper = new RecordingKeeper(new WpfSaveDialogs(() => MainWindow, _paths.MacrosRoot), new MacroSaver(_paths.Emergency), _history, draft, () => DateTime.Now);

        var window = new MainWindow();
        MainWindow = window;
        window.Closing += OnMainClosing;
        window.Closed += (_, _) => Shutdown();
        window.ClicksOnly = _settings.ClicksOnly;
        window.CornerStop = _settings.CornerStop;
        window.Bind(_settings);
        window.Show();

        _tray = new TrayHost();
        var trayCreated = _tray.Create(Resources, Loc.Get("Tray.Tooltip"));
        _tray.ShowRequested += (_, _) => ShowMainWindow();
        _tray.ExitRequested += (_, _) => window.Close();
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

        var session = new MacroSession(_hooks, draft) { ClicksOnly = _settings.ClicksOnly };
        _session = session;
        if (!session.Start())
        {
            _smoke?.Error("the Raw Input receiver or the hotkey window did not start");
        }

        window.Attach(session);
        WireSession(window, session);
        _heartbeat = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => session.Heartbeat(), Dispatcher);
        _heartbeat.Start();

        if (_settings.RecoveredFromCorruption)
        {
            window.ShowMessage("State.SettingsReset");
        }

        // A draft left by a crash or power loss goes into the history, so it is never lost.
        if (draft.TryRecover() is { Actions.Count: > 0 } recovered)
        {
            _keeper.RecordingFinished(recovered);
            session.SetMacro(recovered, trusted: true);
            window.ShowMessage("State.Recovered");
        }

        if (timing is { } t)
        {
            TimingBaseline.Run(window, t.Seconds, t.State, t.File, Shutdown);
            return;
        }

        if (_instance is not null)
        {
            _instance.Received += args => Dispatcher.BeginInvoke(() => OnHandedOver(args));
            _instance.StartListening();
        }

        foreach (var f in files.Take(1))
        {
            OpenFile(f);
        }

        if (_smoke is not null)
        {
            _smoke.DiagnosticsFactory = () => new DiagnosticsWindow(session, _hooks);
            _smoke.LibraryFactory = () => new Library.LibraryWindow(new Core.Storage.MacroLibrary(_paths.MacrosRoot), _ => { }, () => { });
            _smoke.Run(window, trayCreated, hooksInstalled);
        }
    }

    private void WireSession(MainWindow window, MacroSession session)
    {
        session.BeforeRecording = () => Dispatcher.Invoke(BeforeRecording);
        session.RecordingFinished += m => Dispatcher.BeginInvoke(() => _keeper?.RecordingFinished(m));
        session.PreviewRequired += m => Dispatcher.BeginInvoke(() => Preview(m));
        window.SaveRequested += (_, _) => _keeper?.SaveAs();
        window.ClicksOnlyChanged += (_, on) =>
        {
            session.ClicksOnly = on;
            _settings.ClicksOnly = on;
            SaveSettings();
        };
        session.CornerStop = _settings.CornerStop;
        window.CornerStopChanged += (_, on) =>
        {
            session.CornerStop = on;
            _settings.CornerStop = on;
            SaveSettings();
        };
        window.DiagnosticsRequested += (_, _) => ShowDiagnostics();
        window.OpenRequested += (_, _) => AskOpen(Loc.Get("Open.Filter"));
        window.ImportRecRequested += (_, _) => AskOpen(Loc.Get("Open.FilterRec"));
        window.LibraryRequested += (_, _) => ShowLibrary();
        window.RecentRequested += (_, path) => OpenFile(path);
        window.RecentSource = () => _history?.List() ?? [];
        window.EditorRequested += (_, _) => ShowEditor();
        window.ExitRequested += (_, _) => window.Close();
        window.SettingsChanged += (_, _) => SaveSettings();
        window.StateShown += (mode, text) => _tray?.SetTooltip(mode == SessionMode.Recording ? Loc.Get("Tray.Recording") : "ReTasked - " + text);
    }

    /// <summary>Runs on the UI thread before every new recording: the unsaved-recording question, the one-time privacy warning and the
    /// notice when password fields cannot be detected.</summary>
    private bool BeforeRecording()
    {
        if (_keeper is not null && !_keeper.ConfirmReplace())
        {
            return false;
        }

        if (!_settings.FirstRecordingWarningShown && _smoke is null)
        {
            var answer = MessageWindow.Show(Shell!, Loc.Get("Privacy.FirstWarning"), Loc.Get("Privacy.FirstWarningTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.OK)
            {
                return false;
            }

            _settings.FirstRecordingWarningShown = true;
            SaveSettings();
        }

        if (_session is { FocusClassifierAvailable: false } && _smoke is null)
        {
            MessageWindow.Show(Shell!, Loc.Get("Privacy.Unavailable"), Loc.Get("App.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return true;
    }

    private void Preview(Macro macro)
    {
        if (new PreviewWindow(macro) { Owner = Shell }.ShowDialog() == true && _session is { } s)
        {
            if (s.TrustMacro(macro))
            {
                s.Play();
            }
        }
    }

    private void OnHandedOver(string[] args)
    {
        ShowMainWindow();
        foreach (var f in args.Where(a => a != "--show").Take(1))
        {
            OpenFile(f);
        }
    }

    /// <summary>Opens a macro file as untrusted: it is never played on open, and the first Play shows the preview.</summary>
    public void OpenFile(string path)
    {
        if (Shell is not { } window || _session is null || _keeper is null)
        {
            return;
        }

        var name = Path.GetFileName(path);
        if (string.Equals(Path.GetExtension(path), ".rec", StringComparison.OrdinalIgnoreCase))
        {
            ImportRec(path);
            return;
        }

        if (!string.Equals(Path.GetExtension(path), MacroFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            window.ShowMessage("State.Unsupported", name);
            return;
        }

        if (!_keeper.ConfirmReplace())
        {
            return;
        }

        try
        {
            var macro = AtomicFile.ReadMacro(path);
            _keeper.Opened(macro, path);
            _session.SetMacro(macro, trusted: false);
            window.ShowMessage("State.Opened", name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or MacroFormatException)
        {
            window.ShowMessage("State.OpenFailed", name);
        }
    }

    private void AskOpen(string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter, InitialDirectory = _paths.MacrosRoot };
        if (dialog.ShowDialog() == true)
        {
            OpenFile(dialog.FileName);
        }
    }

    /// <summary>A .rec file: the dialog asks for the recording screen; the result is untrusted (preview before the first Play).</summary>
    private void ImportRec(string path)
    {
        if (Shell is not { } window || _session is null || _keeper is null)
        {
            return;
        }

        var name = Path.GetFileName(path);
        byte[] data;
        try
        {
            if (new FileInfo(path).Length > Core.Rec.RecImporter.MaxBytes)
            {
                window.ShowMessage("State.OpenFailed", name);
                return;
            }

            data = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            window.ShowMessage("State.OpenFailed", name);
            return;
        }

        var primary = Platform.Monitors.Win32MonitorSource.Current().Primary;
        var dialog = new RecImportWindow(name, data, primary.Bounds.Width, primary.Bounds.Height, primary.Dpi * 100 / 96);
        if (dialog.ShowDialog() != true || dialog.Result is not { } result || !_keeper.ConfirmReplace())
        {
            return;
        }

        result.Macro.Name = Path.GetFileNameWithoutExtension(path);
        _keeper.RecordingFinished(result.Macro); // not a .retask yet: unsaved, kept in the history
        _session.SetMacro(result.Macro, trusted: false);
        window.ShowMessage("State.Imported", name);
    }

    private void ShowEditor()
    {
        if (_session?.LastMacro is not { } macro)
        {
            Shell?.ShowMessage("State.NothingToPlay");
            return;
        }

        new PreviewWindow(macro, viewOnly: true).Show();
    }

    private void ShowLibrary()
    {
        if (_library is { IsVisible: true })
        {
            _library.Refresh();
            _library.Activate();
            return;
        }

        _library = new Library.LibraryWindow(new Core.Storage.MacroLibrary(_paths.MacrosRoot), OpenFile, () => AskOpen(Loc.Get("Open.FilterRec")));
        _library.Show();
    }

    private void ShowDiagnostics()
    {
        if (_diagnostics is { IsVisible: true })
        {
            _diagnostics.Activate();
            return;
        }

        _diagnostics = new DiagnosticsWindow(_session, _hooks);
        _diagnostics.HelperRequested += (_, _) => StartHelper();
        _diagnostics.Show();
    }

    /// <summary>Consent at every start, then UAC; the helper connects to a fresh pipe with a one-time secret.</summary>
    private void StartHelper()
    {
        if (_session is not { } session || _helperStarting || session.HelperConnected)
        {
            return;
        }

        var owner = (Window?)_diagnostics ?? Shell;
        if (MessageWindow.Show(owner!, Loc.Get("Helper.Consent"), Loc.Get("Helper.ConsentTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }

        var exe = Path.Combine(AppContext.BaseDirectory, "ReTasked.InputHelper.exe");
        HelperPipeServer server;
        try
        {
            server = new HelperPipeServer(exe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Shell?.ShowMessage("Helper.Failed", e.GetType().Name);
            return;
        }

        var args = new HelperArgs(server.PipeName, Convert.FromHexString(server.SecretHex), Environment.ProcessId, session.SignatureNonce, session.StopVk, HelperArgs.DefaultIdle);
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            foreach (var a in args.ToArgs())
            {
                psi.ArgumentList.Add(a);
            }

            Process.Start(psi)?.Dispose();
        }
        catch (Win32Exception e)
        {
            server.Dispose();
            Shell?.ShowMessage("Helper.Failed", e.NativeErrorCode == 1223 ? "UAC" : e.Message);
            return;
        }

        _helperStarting = true;
        new Thread(() =>
        {
            var connection = server.Accept(TimeSpan.FromSeconds(60));
            Dispatcher.BeginInvoke(() =>
            {
                _helperStarting = false;
                if (connection is null)
                {
                    server.Dispose();
                    Shell?.ShowMessage("Helper.Failed", server.RejectReason ?? "?");
                    return;
                }

                session.AttachHelper(connection);
                Shell?.ShowMessage("Helper.Connected");
                _diagnostics?.Refresh();
            });
        })
        { IsBackground = true, Name = "ReTasked helper accept" }.Start();
    }

    private void OnMainClosing(object? sender, CancelEventArgs e)
    {
        if (_smoke is null && _keeper is not null && !_keeper.ConfirmReplace())
        {
            e.Cancel = true;
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save(_paths.Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // settings stay in memory for this session
        }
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
