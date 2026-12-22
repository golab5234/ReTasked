using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using ReTasked.Diagnostics;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Platform.Elevation;
using ReTasked.Platform.Input;
using ReTasked.Platform.Safety;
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
    private ErrorHandling? _errors;
    private AppPaths _paths = AppPaths.Current();
    private AppSettings _settings = new();
    private RecordingKeeper? _keeper;
    private RecordingHistory? _history;
    private DiagnosticsWindow? _diagnostics;
    private Library.LibraryWindow? _library;
    private Library.MacroShortcuts? _shortcuts;
    private Editor.EditorWindow? _editor;
    private Preferences.SettingsWindow? _preferences;
    private readonly CultureInfo _systemCulture = CultureInfo.CurrentUICulture;
    private bool _closing;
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

            _errors = new ErrorHandling(_paths.Logs);
            _errors.Install(this);
        }

        if (_smoke is not null)
        {
            try
            {
                Start(files, timing);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _smoke.Fail(ex);
            }
        }
        else if (_errors is not null)
        {
            StartupGuard.Run(() => Start(files, timing), _errors.Show, Shutdown);
        }
        else
        {
            Start(files, timing);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updateTimer?.Stop();
        _updateClient?.Dispose();
        _heartbeat?.Stop();
        _session?.Dispose();
        _hooks?.Dispose();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void Start(string[] files, (int Seconds, string State, string File)? timing)
    {
        HotkeyText.DisplayName = KeyNames.Display; // key names as the keyboard layout calls them, never a code
        _settings = AppSettings.Load(_paths.Settings, _instance is not null && InstallerOptIn());
        Loc.Culture = Appearance.ResolveCulture(_settings.Language, _systemCulture);
        Appearance.Apply(Resources, _settings, SystemParameters.HighContrast);
        // Every window gets a dark title bar in the dark theme (set when it loads; the bar has no title bar).
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w)
            {
                DarkTitleBar(w);
                // The bar scales its own content (it is placed in screen pixels).
                if (w is not ReTasked.MainWindow && w.Content is FrameworkElement content)
                {
                    content.SetResourceReference(FrameworkElement.LayoutTransformProperty, Appearance.ScaleKey);
                }
            }
        }));
        var draft = new DraftStore(_paths.Drafts);
        _history = new RecordingHistory(_paths.History);
        _keeper = new RecordingKeeper(new WpfSaveDialogs(() => MainWindow, _paths.MacrosRoot), new MacroSaver(_paths.Emergency), _history, draft, () => DateTime.Now);

        var window = new MainWindow();
        MainWindow = window;
        window.Closing += OnMainClosing;
        window.Closed += (_, _) =>
        {
            _closing = true; // windows closed by the shutdown are not an answer of the user
            Shutdown();
        };
        window.ClicksOnly = _settings.ClicksOnly;
        window.CornerStop = _settings.CornerStop;
        window.Bind(_settings);
        window.Show();

        _tray = new TrayHost();
        var trayCreated = _tray.Create(Resources, Loc.Get("Tray.Tooltip"), _settings.UpdateChannel == "beta", _instance is null);
        _tray.ShowRequested += (_, _) => ShowMainWindow();
        _tray.PreferencesRequested += (_, _) => ShowPreferences();
        _tray.StopRequested += (_, _) => _session?.Stop("Tray");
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

        session.ApplyHotkeys(_settings.Hotkeys); // the saved shortcuts (checked when read), before anything shows a key

        var index = LibraryIndex.Load(_paths.LibraryIndex);
        _shortcuts = new Library.MacroShortcuts(index, new MacroLibrary(_paths.MacrosRoot))
        {
            Apply = session.ApplyMacroHotkeys,
            ProgramKeys = () => session.Hotkeys,
            Suspend = session.SuspendHotkeys,
            Idle = () => session.Mode == SessionMode.Idle,
            StopTicket = () => session.StopTicket,
            Play = session.PlayLibrary,
            Ask = (macro, changed) => PreviewDialog(macro, changed),
            Message = (key, arg) => Shell?.ShowMessage(key, arg),
        };
        var macrosOff = _shortcuts.ApplyAll();
        _keeper.Saved += (macro, path, sha256) => _shortcuts.Saved(path, sha256, session.LastMacroTrusted && ReferenceEquals(session.LastMacro, macro));

        window.Attach(session);
        WireSession(window, session);
        _heartbeat = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => session.Heartbeat(), Dispatcher);
        _heartbeat.Start();

        if (_settings.RecoveredFromCorruption)
        {
            window.ShowMessage("State.SettingsReset");
        }
        else if (_settings.HotkeysRepaired)
        {
            window.ShowMessage("Hotkeys.Repaired");
        }
        else if (index.Repaired || index.Unreadable)
        {
            window.ShowMessage("Library.IndexRepaired");
        }
        else if (macrosOff.Count > 0)
        {
            window.ShowMessage("Library.ShortcutsOff", string.Join(", ", macrosOff));
        }

        // A draft left by a crash or power loss goes into the history, so it is never lost.
        if (draft.TryRecover() is { Actions.Count: > 0 } recovered)
        {
            _keeper.RecordingFinished(recovered);
            session.SetMacro(recovered, trusted: false);
            window.ShowMessage("State.Recovered");
        }
        else if (draft.LastRecoveryError is not null)
        {
            window.ShowMessage("State.DraftDamaged");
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
            _smoke.ExtraWindows = () =>
            [
                ("library.png", new Library.LibraryWindow(new Core.Storage.MacroLibrary(_paths.MacrosRoot), _ => { }, () => { }, _shortcuts)),
                ("editor.png", new Editor.EditorWindow(new Macro
                {
                    Actions = { new KeyAction(0, 65, 30, false, true), new KeyAction(80500, 65, 30, false, false), new WheelAction(240000, 120, false) },
                }, _ => false)),
                ("settings.png", new Preferences.SettingsWindow(_settings, () => { })),
                ("onboarding.png", new Preferences.OnboardingWindow(_settings, session.HotkeyResults, () => { }, () => { })),
            ];
            _smoke.Run(window, trayCreated, hooksInstalled);
        }
        else
        {
            StartNotifications(window, session, _tray);
            if (!_settings.OnboardingDone)
            {
                ShowOnboarding(session);
            }
            else
            {
                CheckUpdates();
            }
        }
    }

    private void WireSession(MainWindow window, MacroSession session)
    {
        session.BeforeRecording = () => Dispatcher.Invoke(BeforeRecording);
        session.RecordingFinished += m =>
        {
            _completed.Enqueue(m);
            Dispatcher.BeginInvoke(CommitRecordings);
        };
        session.PreviewRequired += m => Dispatcher.BeginInvoke(() => Preview(m));
        session.MacroHotkeyPressed += (key, ticket) => Dispatcher.BeginInvoke(() => _ = _shortcuts?.Pressed(key, ticket));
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
        window.PreferencesRequested += (_, _) => ShowPreferences();
        window.RecentRequested += (_, path) => OpenFile(path);
        window.RecentSource = () => _history?.List() ?? [];
        window.EditorRequested += (_, _) => ShowEditor();
        window.ExitRequested += (_, _) => window.Close();
        window.SettingsChanged += (_, _) => SaveSettings();
        window.StateShown += (mode, text) => _tray?.SetState(mode,
            mode == SessionMode.Recording ? Loc.Get("Tray.Recording") : "ReTasked - " + text, Resources);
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
            var record = _session?.Hotkeys.Record?.ToString() ?? Loc.Get("Bar.Record");
            var answer = MessageWindow.Show(Shell!, string.Format(CultureInfo.CurrentCulture, Loc.Get("Privacy.FirstWarning"), record), Loc.Get("Privacy.FirstWarningTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel);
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
        if (PreviewDialog(macro, changed: false) && _session is { } s)
        {
            if (s.TrustMacro(macro))
            {
                s.Play();
            }
        }
    }

    private bool PreviewDialog(Macro macro, bool changed) => new PreviewWindow(macro, changed) { Owner = Shell }.ShowDialog() == true;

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

        if (_session.Mode != SessionMode.Idle)
        {
            window.ShowMessage("State.Busy");
            return;
        }

        if (!_keeper.ConfirmReplace())
        {
            return;
        }

        try
        {
            var macro = AtomicFile.ReadMacro(path);
            // A hotkey may have started recording or playback while the question was open.
            if (!_session.SetMacro(macro, trusted: false))
            {
                window.ShowMessage("State.Busy");
                return;
            }

            _keeper.Opened(macro, path);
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
        if (_session.Mode != SessionMode.Idle)
        {
            window.ShowMessage("State.Busy");
            return;
        }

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
        if (dialog.ShowDialog() != true || dialog.Result is not { } result || _session.Mode != SessionMode.Idle || !_keeper.ConfirmReplace())
        {
            return;
        }

        result.Macro.Name = Path.GetFileNameWithoutExtension(path);
        // A hotkey may have started recording or playback while the question was open.
        if (!_session.SetMacro(result.Macro, trusted: false))
        {
            window.ShowMessage("State.Busy");
            return;
        }

        var kept = _keeper.RecordingFinished(result.Macro); // not a .retask yet: unsaved, kept in the history
        window.ShowMessage(kept ? "State.Imported" : "State.HistoryFailed", name);
    }

    private void ShowEditor()
    {
        if (_session?.LastMacro is not { } macro)
        {
            Shell?.ShowMessage("State.NothingToPlay", _session?.RecordHint ?? string.Empty);
            return;
        }

        if (_editor is not null)
        {
            _editor.CancelPointing();
            _editor.WindowState = WindowState.Normal;
            _editor.Activate();
            return;
        }

        _editor = new Editor.EditorWindow(macro, edited =>
        {
            if (_keeper is null || !_session.TryApplyEdit(macro, edited))
            {
                return false;
            }

            if (!_keeper.Edited(edited))
            {
                Shell?.ShowMessage("State.HistoryFailed");
            }

            return true;
        });
        var editor = _editor;
        editor.CanPick = () => _session?.Mode == SessionMode.Idle;
        editor.ChosenWindow = () => _session?.TargetWindow ?? 0;
        editor.BarBounds = () => Shell is { Handle: not 0 } bar ? Platform.Shell.BarNative.WindowRect(bar.Handle) : null;
        _editor.CaptureChanged += active => _session.CaptureShortcut = active
            ? vk => Dispatcher.BeginInvoke(() => editor.CaptureShortcut(vk)) : null;
        _editor.Closed += (_, _) => _editor = null;
        _editor.Show();
    }

    private void ShowLibrary()
    {
        if (_library is { IsVisible: true })
        {
            _library.Refresh();
            _library.Activate();
            return;
        }

        _library = new Library.LibraryWindow(new Core.Storage.MacroLibrary(_paths.MacrosRoot), OpenFile, () => AskOpen(Loc.Get("Open.FilterRec")), _shortcuts);
        _library.Show();
    }

    private static void DarkTitleBar(Window window)
    {
        if (new System.Windows.Interop.WindowInteropHelper(window).Handle is var h && h != 0)
        {
            ReTasked.Platform.Shell.BarNative.SetDarkTitleBar(h, ThemeService.Current == AppTheme.Dark);
        }
    }

    /// <summary>A choice in the settings window or the introduction: applied without a restart and saved.</summary>
    private void ApplySettings()
    {
        Loc.Culture = Appearance.ResolveCulture(_settings.Language, _systemCulture);
        Appearance.Apply(Resources, _settings, SystemParameters.HighContrast);
        foreach (Window w in Windows)
        {
            DarkTitleBar(w);
        }

        Shell?.ApplyMouseMode();
        Shell?.RefreshLanguage();
        _library?.Refresh();
        SaveSettings();
        CheckUpdates();
    }

    /// <summary>A checked shortcut change from the settings: applied everywhere at once, shown on the bar and saved.</summary>
    private IReadOnlyList<HotkeyRegistration>? ChangeHotkeys(HotkeySettings keys)
    {
        if (_session is not { } session)
        {
            return null;
        }

        var results = session.ApplyHotkeys(keys);
        _shortcuts?.ApplyAll(); // a macro shortcut that collided with the old keys may work now
        _settings.Hotkeys = keys;
        _settings.HotkeysRepaired = false;
        Shell?.RefreshHotkeys();
        SaveSettings();
        return results;
    }

    private void ShowPreferences()
    {
        if (_preferences is { IsVisible: true })
        {
            _preferences.Activate();
            return;
        }

        _preferences = new Preferences.SettingsWindow(_settings, ApplySettings);
        if (_session is { } session)
        {
            _preferences.BindHotkeys(session.Hotkeys, _settings.HotkeysRepaired, ChangeHotkeys, session.SuspendHotkeys, () => session.Mode == SessionMode.Idle,
                () => _shortcuts?.All ?? []);
        }

        _preferences.Closed += (_, _) => Shell?.Wake();
        _preferences.OpenReleaseRequested += (_, _) => OpenRelease();
        _preferences.RepairRequested += (_, _) => StartHelper(_preferences);
        RefreshNotices();
        _preferences.Show();
    }

    private void ShowOnboarding(MacroSession session)
    {
        Preferences.OnboardingWindow? window = null;
        window = new Preferences.OnboardingWindow(_settings, session.HotkeyResults, ApplySettings, () => new InputTesterWindow(session) { Owner = window }.Show());
        window.Closed += (_, _) =>
        {
            if (!_closing)
            {
                _settings.OnboardingDone = true;
                SaveSettings();
                CheckUpdates();
            }
        };
        window.Show();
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
    private void StartHelper(Window? source = null)
    {
        if (_session is not { } session || _helperStarting || session.HelperConnected)
        {
            return;
        }

        var owner = source ?? (Window?)_diagnostics ?? Shell;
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
            if (e.NativeErrorCode != 1223)
            {
                Shell?.ShowMessage("Helper.Failed", e.Message);
            }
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
                _lastNotice = "Helper.Connected";
                RefreshNotices();
                _diagnostics?.Refresh();
            });
        })
        { IsBackground = true, Name = "ReTasked helper accept" }.Start();
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Macro> _completed = new();

    private void CommitRecordings()
    {
        while (_completed.TryDequeue(out var recording))
        {
            if (_keeper?.RecordingFinished(recording) == false)
            {
                Shell?.ShowMessage("State.HistoryFailed");
            }
        }
    }

    private void OnMainClosing(object? sender, CancelEventArgs e)
    {
        _session?.Stop("Close");
        CommitRecordings();
        if (_smoke is null && _keeper is not null && !_keeper.ConfirmReplace())
        {
            e.Cancel = true;
            return;
        }
        if (_editor is { } editor)
        {
            editor.CancelPointing(); // it is hidden while the user points at a place
            editor.Close();
            e.Cancel = editor.IsVisible;
        }
    }

    private bool SaveSettings()
    {
        try
        {
            _settings.Save(_paths.Settings);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell?.ShowMessage("Prefs.SaveFailed");
            foreach (Window window in Windows)
            {
                if (window.FindName("Appearance") is Preferences.AppearancePanel panel)
                {
                    panel.ShowSaveFailure();
                }
            }
            return false;
        }
    }

    private void ShowMainWindow()
    {
        if (Shell is { } w)
        {
            w.Show();
            if (w.WindowState == WindowState.Minimized)
            {
                w.WindowState = WindowState.Normal;
            }

            w.Wake();
            w.Activate();
        }
    }
}
