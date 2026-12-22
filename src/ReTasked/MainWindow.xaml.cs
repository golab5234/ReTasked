using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ReTasked.Themes;
using System.Windows.Threading;
using ReTasked.Core.Bar;
using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Shell;
using ReTasked.Storage;

namespace ReTasked;

/// <summary>The compact bar (the main window). Never activated (WS_EX_NOACTIVATE + MA_NOACTIVATE) unless "bar keyboard mode" is on,
/// visible on the taskbar, topmost, excluded from capture, snapped to work-area edges, positioned per monitor layout, dimmed and hidden
/// at an edge when idle (OLED, <see cref="BarIdle"/>). Every command also has a global hotkey (<see cref="RunCommand"/>).</summary>
public partial class MainWindow : Window
{
    private static readonly int[] SpeedSteps = [250, 500, 1000, 2000, 4000, 8000];
    private const int PollMs = 66; // 15 Hz cursor poll
    private const int SnapDip = 16;
    private readonly BarIdle _idle = new(new BarIdleSettings(), Environment.TickCount64);
    private readonly DispatcherTimer _poll;
    private Notifications.NoticeOverlay? _overlay;
    private MacroSession? _session;
    private AppSettings _settings = new();
    private nint _hwnd;
    private PixelRect _anchor;

    /// <summary>Where the owner put the bar; <see cref="_anchor"/> may sit higher while the advanced panel needs the room.</summary>
    private PixelRect _home;
    private BarVisual _visual;
    private bool _keyboardMode;
    private bool _advancedKeyboard;
    private bool _dragging;
    private int _nextSpot;
    private DispatcherTimer? _slide;
    private bool _filling;
    private (SessionMode Mode, string? Key, string? Arg) _shown;

    /// <param name="themeResources">Only for hosting without App (UI snapshot tests): the theme dictionary to use.</param>
    public MainWindow(ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        _poll = new DispatcherTimer(TimeSpan.FromMilliseconds(PollMs), DispatcherPriority.Background, (_, _) => Poll(), Dispatcher);
        foreach (var s in SpeedSteps)
        {
            SpeedBox.Items.Add(SpeedLabel(s));
        }

        MouseModeBox.SelectedIndex = 0;
        TargetBox.Items.Add(new ComboBoxItem { Content = Loc.Get("Adv.Target.Front"), Tag = (nint)0 });
        TargetBox.SelectedIndex = 0;
        ApplyTooltips(HotkeySettings.Default);
        ShowLoop();
        ShowSpeed();
    }

    public event EventHandler? SaveRequested;

    public event EventHandler? OpenRequested;

    public event EventHandler? ImportRecRequested;

    public event EventHandler? LibraryRequested;

    public event EventHandler? EditorRequested;

    public event EventHandler? DiagnosticsRequested;

    public event EventHandler? PreferencesRequested;

    public event EventHandler? ExitRequested;

    public event EventHandler<string>? RecentRequested;

    public event EventHandler<bool>? ClicksOnlyChanged;

    public event EventHandler<bool>? CornerStopChanged;

    /// <summary>A bar option or the bar position changed: the app saves the settings.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>(mode, text) after every state change, on the UI thread: the tray mirrors the recording indicator.</summary>
    public event Action<SessionMode, string>? StateShown;

    /// <summary>The element rendered into screenshots (the window content).</summary>
    public FrameworkElement SnapshotRoot => Root;

    /// <summary>Only for UI snapshots: the bar in one state ("ready", "recording", "playing", "disabled") without a session.</summary>
    public void ShowStateForSnapshot(string state)
    {
        switch (state)
        {
            case "recording":
                ShowState(SessionMode.Recording, "State.Recording", null);
                break;
            case "playing":
                ShowState(SessionMode.Playing, "State.Playing", null);
                break;
            case "icons":
                ShowState(SessionMode.Idle, null, null);
                ApplyLabels(false);
                break;
            case "disabled":
                ShowState(SessionMode.Idle, null, null);
                Root.IsEnabled = false;
                break;
            default:
                ShowState(SessionMode.Idle, null, null);
                break;
        }
    }

    /// <summary>Paths of recent macros for the Advanced panel (newest first).</summary>
    public Func<IReadOnlyList<string>>? RecentSource { get; set; }

    /// <summary>True when Windows accepted WDA_EXCLUDEFROMCAPTURE for the bar.</summary>
    public bool ExcludedFromCapture { get; private set; }

    public nint Handle => _hwnd;

    public bool KeyboardMode => _keyboardMode;

    public BarVisual Visual => _visual;

    public bool CornerStop
    {
        get => CornerStopItem.IsChecked;
        set => CornerStopItem.IsChecked = value;
    }

    public bool ClicksOnly
    {
        get => ClicksOnlyItem.IsChecked;
        set => ClicksOnlyItem.IsChecked = value;
    }

    /// <summary>Takes the saved bar options (position, idle behaviour, loops, speed, randomness).</summary>
    public void Bind(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        DimItem.IsChecked = settings.BarDim;
        HideItem.IsChecked = settings.BarHideAtEdge;
        LabelsItem.IsChecked = settings.BarLabels;
        ApplyMouseMode();
        ApplyLabels(settings.BarLabels);
        _idle.Settings = _idle.Settings with { Dim = settings.BarDim, HideAtEdge = settings.BarHideAtEdge };
        _filling = true;
        LoopsBox.Text = settings.Loops.ToString(CultureInfo.CurrentCulture);
        RandomBox.IsChecked = settings.RandomOn;
        RandomMsBox.Text = settings.RandomMs.ToString(CultureInfo.CurrentCulture);
        _filling = false;
        PushOptions();
    }

    /// <summary>Connects the bar to the record and play session.</summary>
    public void Attach(MacroSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        session.Changed += (mode, key, arg) => Dispatcher.BeginInvoke(() => ShowState(mode, key, arg));
        session.BarCommand += c => Dispatcher.BeginInvoke(() => RunCommand(c));
        PushOptions();
        RefreshHotkeys();
    }

    /// <summary>The shortcuts changed (or the bar was attached): tooltips, names, warnings and the corner option show the current keys.</summary>
    public void RefreshHotkeys()
    {
        var keys = _session?.Hotkeys ?? HotkeySettings.Default;
        ApplyTooltips(keys);
        ShowHotkeyWarnings();
        var forced = keys.EmergencyStop is null; // without a stop key the corner stop cannot be switched off
        CornerStopItem.IsEnabled = !forced;
        CornerStopItem.IsChecked = forced || _settings.CornerStop;
        CornerStopItem.ToolTip = forced ? Loc.Get("Bar.CornerStopForced") : null;
    }

    /// <summary>The mouse mode of the settings (also changed by the introduction): the bar shows and uses it.</summary>
    public void ApplyMouseMode()
    {
        var filling = _filling;
        _filling = true;
        MouseModeBox.SelectedIndex = _settings.MouseMode switch { "desktop" => 1, "game" => 2, _ => 0 };
        _filling = filling;
        PushOptions();
    }

    /// <summary>The language changed: the texts set from code are written again (XAML strings update by themselves).</summary>
    public void RefreshLanguage()
    {
        RefreshHotkeys();
        ((ComboBoxItem)TargetBox.Items[0]).Content = Loc.Get("Adv.Target.Front");
        ShowState(_shown.Mode, _shown.Key, _shown.Arg);
        ShowLoop();
        ShowSpeed();
        ShowHotkeyWarnings();
    }

    private void ShowHotkeyWarnings()
    {
        var failed = _session?.HotkeyResults.Where(r => !r.Registered).ToList() ?? [];
        StateText.ToolTip = failed.Count == 0 ? null : string.Join(
            Environment.NewLine,
            failed.Select(f => string.Format(CultureInfo.CurrentCulture, Loc.Get("Warn.Hotkey"), f.Key, f.ProbableUser ?? Loc.Get("Warn.UnknownUser"))));
    }

    /// <summary>Shows a localised message in the state line (keeps the current mode colour).</summary>
    public void ShowMessage(string key, string? arg = null) => ShowState(_session?.Mode ?? SessionMode.Idle, key, arg);

    /// <summary>A bar command from its global hotkey or a button.</summary>
    public void RunCommand(HotkeyCommand command)
    {
        _idle.Activity(Environment.TickCount64);
        switch (command)
        {
            case HotkeyCommand.Open:
                OpenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case HotkeyCommand.Save:
                SaveRequested?.Invoke(this, EventArgs.Empty);
                break;
            case HotkeyCommand.Loop:
                ToggleLoop();
                break;
            case HotkeyCommand.Speed:
                NextSpeed();
                break;
            case HotkeyCommand.Settings:
                SetKeyboardMode(true);
                OpenSettingsMenu();
                break;
            case HotkeyCommand.Editor:
                EditorRequested?.Invoke(this, EventArgs.Empty);
                break;
            case HotkeyCommand.Advanced:
                ToggleAdvanced();
                break;
            case HotkeyCommand.KeyboardMode:
                SetKeyboardMode(!_keyboardMode);
                break;
            case HotkeyCommand.MoveBar:
                MoveToSpot((BarSpot)(_nextSpot++ % 6));
                break;
            default:
                break;
        }
    }

    /// <summary>"Bar keyboard mode": removes WS_EX_NOACTIVATE so the bar can be focused by the keyboard and screen readers.</summary>
    public void SetKeyboardMode(bool on)
    {
        _keyboardMode = on;
        KeyboardItem.IsChecked = on;
        if (_hwnd == 0)
        {
            return;
        }

        BarNative.SetBarStyles(_hwnd, noActivate: !on);
        if (on)
        {
            Wake();
            Activate();
            OpenButton.Focus();
        }

        ShowMessage(on ? "Bar.KeyboardOn" : "Bar.KeyboardOff");
    }

    /// <summary>Only for UI snapshots: shows the Advanced panel without animation or keyboard mode.</summary>
    public void ShowAdvancedForSnapshot()
    {
        AdvancedPanel.Visibility = Visibility.Visible;
        BarProps.SetState(AdvancedButton, "On");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        BarNative.SetBarStyles(_hwnd, noActivate: true);
        ExcludedFromCapture = BarNative.ExcludeFromCapture(_hwnd);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        CheckTaskbarClick();
        Wake();
    }

    private void CheckTaskbarClick()
    {
        var point = BarNative.Cursor();
        if (_session?.Mode == SessionMode.Recording && BarNative.IsTaskbar(point))
        {
            _session.ExcludeWindowClick(point);
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e)
    {
        _session?.ExcludeWindowClick(BarNative.Cursor());
        BarNative.Minimize(_hwnd);
    }

    private void OnCloseBar(object sender, RoutedEventArgs e)
    {
        _session?.ExcludeWindowClick(BarNative.Cursor());
        Close();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        CheckTaskbarClick();
        _slide?.Stop();
        if (WindowState == WindowState.Normal)
        {
            BarNative.MoveTo(_hwnd, _anchor.X, _anchor.Y);
            ExcludedFromCapture = BarNative.ExcludeFromCapture(_hwnd);
            Wake();
        }
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        PlaceInitially();
        // After the native window has its new size (SizeChanged comes first): the open advanced panel stays on screen.
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, KeepVisible);
        _poll.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _poll.Stop();
        _slide?.Stop();
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SaveRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Key == Key.Escape && _keyboardMode && !SettingsMenu.IsOpen)
        {
            e.Handled = true;
            if (AdvancedPanel.IsVisible)
            {
                ToggleAdvanced();
            }
            else
            {
                SetKeyboardMode(false);
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == BarNative.WmMouseActivate && !_keyboardMode)
        {
            handled = true;
            return BarNative.MaNoActivate;
        }

        // Display or work-area change (monitor unplugged, taskbar moved, DPI change): back to a visible place.
        if (msg is 0x007E or 0x02E0 or 0x001A && _hwnd != 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, PlaceInitially);
        }

        if (msg == 0x007E)
        {
            _session?.RefreshLayout(); // WM_DISPLAYCHANGE: recording and playback use the new monitors at once
        }

        return 0;
    }

    private static string SpeedLabel(int permille) => (permille / 1000.0).ToString("0.##", CultureInfo.CurrentCulture) + "x";

    private void ApplyTooltips(HotkeySettings keys)
    {
        void Tip(FrameworkElement e, string key, HotkeyCommand command)
        {
            var name = Loc.Get(key);
            var tip = keys.KeyOf(command) is { } k ? name + " (" + k + ")" : name;
            e.ToolTip = tip;
            AutomationProperties.SetName(e, name);
            AutomationProperties.SetHelpText(e, tip);
        }

        Tip(OpenButton, "Bar.Open", HotkeyCommand.Open);
        Tip(SaveButton, "Bar.Save", HotkeyCommand.Save);
        Tip(RecordButton, "Bar.Record", HotkeyCommand.Record);
        Tip(PlayButton, "Bar.Play", HotkeyCommand.Play);
        Tip(LoopButton, "Bar.Loop", HotkeyCommand.Loop);
        Tip(SpeedButton, "Bar.Speed", HotkeyCommand.Speed);
        Tip(SettingsButton, "Bar.Settings", HotkeyCommand.Settings);
        Tip(EditorButton, "Bar.Editor", HotkeyCommand.Editor);
        Tip(AdvancedButton, "Bar.Advanced", HotkeyCommand.Advanced);
        KeyboardItem.Header = Loc.Get("Bar.KeyboardMode") + (keys.KeyOf(HotkeyCommand.KeyboardMode) is { } km ? " (" + km + ")" : string.Empty);
        MoveItem.ToolTip = keys.KeyOf(HotkeyCommand.MoveBar) is { } mb ? Loc.Get("Bar.MoveNext") + " (" + mb + ")" : null;
    }

    private void ShowState(SessionMode mode, string? key, string? arg)
    {
        _shown = (mode, key, arg);
        var text = key is null ? Loc.Get("State.Ready") : Loc.Get(key);
        if (arg is not null && text.Contains("{0}", StringComparison.Ordinal))
        {
            text = string.Format(CultureInfo.CurrentCulture, text, arg);
        }

        if (mode == SessionMode.Paused)
        {
            text = Loc.Get("State.PausedPrefix") + " " + text;
        }

        StateText.Text = text;
        var (brush, icon) = mode switch
        {
            SessionMode.Recording => ("Brush.State.Recording", "Icon.Record"),
            SessionMode.Playing => ("Brush.State.Playing", "Icon.Play"),
            SessionMode.Paused => ("Brush.State.Paused", "Icon.Pause"),
            _ => ("Brush.State.Idle", "Icon.Dot"),
        };
        StateText.SetResourceReference(TextBlock.ForegroundProperty, brush);
        StateIcon.SetResourceReference(IconView.ForegroundProperty, brush);
        StateIcon.SetResourceReference(IconView.DataProperty, icon);
        StateIcon.Filled = mode != SessionMode.Paused;

        // Play/Stop is one button: the stop square while a macro plays (shape and name change, not only the colour).
        var busy = mode is SessionMode.Playing or SessionMode.Paused;
        PlayIcon.SetResourceReference(IconView.DataProperty, busy ? "Icon.Stop" : "Icon.Play");
        PlayLabel.Text = Loc.Get(busy ? "Bar.Stop" : "Bar.Play");
        BarProps.SetState(PlayButton, busy ? "Playing" : string.Empty);
        AutomationProperties.SetName(PlayButton, Loc.Get(busy ? "Bar.Stop" : "Bar.Play"));
        PlayButton.ToolTip = Loc.Get(busy ? "Bar.Stop" : "Bar.Play") + " (" + ((busy ? _session?.Hotkeys.EmergencyStop : _session?.Hotkeys.Play)?.ToString() ?? "-") + ")";
        RecordIcon.SetResourceReference(IconView.DataProperty, mode == SessionMode.Recording ? "Icon.Stop" : "Icon.Record");
        RecordLabel.Text = Loc.Get(mode == SessionMode.Recording ? "Bar.Stop" : "Bar.Record");
        BarProps.SetState(RecordButton, mode == SessionMode.Recording ? "Recording" : string.Empty);
        SaveButton.IsEnabled = mode != SessionMode.Recording;
        OpenButton.IsEnabled = mode == SessionMode.Idle;
        _idle.Activity(Environment.TickCount64);
        StateShown?.Invoke(mode, text);
    }

    // ---- placement -------------------------------------------------------------------------------------------------

    private (List<PixelRect> Areas, PixelRect Primary) UsableAreas()
    {
        var taskbar = BarNative.TaskbarRect();
        var list = BarNative.WorkAreas();
        var areas = list.Select(a => BarPlacement.UsableArea(a.Work, taskbar)).ToList();
        var primary = list.Count == 0 ? new PixelRect(0, 0, 1920, 1080) : BarPlacement.UsableArea(list.FirstOrDefault(a => a.Primary, list[0]).Work, taskbar);
        if (areas.Count == 0)
        {
            areas.Add(primary);
        }

        return (areas, primary);
    }

    private PixelRect AreaOf(PixelRect bar, List<PixelRect> areas, PixelRect primary)
    {
        var visible = BarPlacement.EnsureVisible(bar, areas, primary);
        return areas.FirstOrDefault(a => a.Contains(visible.X, visible.Y), primary);
    }

    private string LayoutKey() => BarPlacement.LayoutKey(Win32MonitorSource.Current().Monitors);

    private void PlaceInitially()
    {
        if (_hwnd == 0)
        {
            return;
        }

        var (areas, primary) = UsableAreas();
        var size = BarNative.WindowRect(_hwnd);
        var rect = _settings.BarPositions.TryGetValue(LayoutKey(), out var p)
            ? size with { X = p.X, Y = p.Y }
            : BarPlacement.At(BarSpot.TopCenter, size.Width, size.Height, primary);
        SetAnchor(BarPlacement.EnsureVisible(rect, areas, primary), save: false);
    }

    private void KeepVisible()
    {
        if (_hwnd == 0 || _dragging || WindowState == WindowState.Minimized || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var (areas, primary) = UsableAreas();
        var size = BarNative.WindowRect(_hwnd);
        // From the owner's place, not from the last clamped one: closing the advanced panel brings the bar back.
        var anchor = _home with { Width = size.Width, Height = size.Height };
        SetAnchor(BarPlacement.EnsureVisible(anchor, areas, primary), save: false, home: false);
    }

    private void SetAnchor(PixelRect rect, bool save, bool home = true)
    {
        _anchor = rect;
        if (home)
        {
            _home = rect;
        }

        _slide?.Stop();
        BarNative.MoveTo(_hwnd, rect.X, rect.Y);
        // Keep the previous visual until Poll has restored opacity and native hit testing.
        if (_visual.Look != BarLook.Awake)
        {
            Wake();
        }

        if (save)
        {
            _settings.BarPositions[LayoutKey()] = (rect.X, rect.Y);
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void MoveToSpot(BarSpot spot)
    {
        var (areas, primary) = UsableAreas();
        var area = AreaOf(_anchor, areas, primary);
        var size = BarNative.WindowRect(_hwnd);
        Wake();
        SetAnchor(BarPlacement.At(spot, size.Width, size.Height, area), save: true);
    }

    private void OnGripDown(object sender, MouseButtonEventArgs e)
    {
        Wake();
        _dragging = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // the button was already released
        }
        finally
        {
            _dragging = false;
        }

        var (areas, primary) = UsableAreas();
        var now = BarNative.WindowRect(_hwnd);
        var area = AreaOf(now, areas, primary);
        var threshold = (int)Math.Round(SnapDip * VisualTreeHelper.GetDpi(this).DpiScaleX);
        SetAnchor(BarPlacement.Snap(BarPlacement.EnsureVisible(now, areas, primary), area, threshold), save: true);
    }

    // ---- OLED idle state -------------------------------------------------------------------------------------------

    public void ShowOverlay(string key)
    {
        _overlay?.Close();
        _overlay = new Notifications.NoticeOverlay(key, Resources) { Owner = this };
        _overlay.Closed += (_, _) => _overlay = null;
        _overlay.Show();
    }

    internal void Wake()
    {
        _idle.Activity(Environment.TickCount64);
        Poll();
    }

    private void Poll()
    {
        if (_hwnd == 0 || _dragging || WindowState == WindowState.Minimized)
        {
            return;
        }

        var (areas, primary) = UsableAreas();
        var area = AreaOf(_anchor, areas, primary);
        // The taskbar counts as occupied: the bar never hides over it.
        var edge = BarPlacement.HideEdge(_anchor, area, areas, Win32MonitorSource.Current().Monitors.Select(m => m.Bounds).ToList(), BarNative.TaskbarRect());
        var cursor = BarNative.Cursor();
        var inside = BarNative.WindowRect(_hwnd).Contains(cursor.X, cursor.Y);
        var hold = _keyboardMode || SettingsMenu.IsOpen || AdvancedPanel.IsVisible || IsMouseCaptured
            || ComponentDispatcher.IsThreadModal || HasVisibleDialog();
        var v = _idle.Update(Environment.TickCount64, inside, edge != BarEdge.None, hold);
        if (v == _visual)
        {
            return; // redraw only on a change: nothing animates while the state stays the same
        }

        _visual = v;
        BarNative.SetClickThrough(_hwnd, v.ClickThrough);
        Fade(v.Look == BarLook.Awake ? 1.0 : (double)FindResource("Bar.DimOpacity"));
        var peek = (int)Math.Round((double)FindResource("Bar.Peek") * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var target = v.Look switch
        {
            BarLook.Hidden => BarPlacement.Hidden(_anchor, area, edge, peek),
            BarLook.Dimmed => BarPlacement.Clamp(_anchor with { X = _anchor.X + DriftSign(_anchor.X, area.X) * v.DriftX, Y = _anchor.Y + DriftSign(_anchor.Y, area.Y) * v.DriftY }, area),
            _ => _anchor,
        };
        SlideTo(target);
    }

    private bool HasVisibleDialog()
    {
        if (Application.Current is not { } app)
        {
            return false;
        }

        foreach (Window window in app.Windows)
        {
            if (window != this && window is not Notifications.NoticeOverlay
                && window.IsVisible && window.WindowState != WindowState.Minimized)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Drift goes away from the edge the bar touches, so a snapped bar never leaves its screen.</summary>
    private static int DriftSign(int pos, int areaStart) => pos <= areaStart ? 1 : -1;

    private static bool Animate => SystemParameters.ClientAreaAnimation;

    private void Fade(double to)
    {
        if (Animate)
        {
            BarContent.BeginAnimation(OpacityProperty, new DoubleAnimation(to, (Duration)FindResource("Motion.Normal")));
        }
        else
        {
            BarContent.BeginAnimation(OpacityProperty, null);
            BarContent.Opacity = to;
        }
    }

    /// <summary>Moves the window to <paramref name="target"/>: a 200 ms slide that ends, or a jump when animations are off.</summary>
    private void SlideTo(PixelRect target)
    {
        _slide?.Stop();
        var from = BarNative.WindowRect(_hwnd);
        if (!Animate || from == default)
        {
            BarNative.MoveTo(_hwnd, target.X, target.Y);
            return;
        }

        var total = ((Duration)FindResource("Motion.Normal")).TimeSpan.TotalMilliseconds;
        var start = Environment.TickCount64;
        _slide = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) =>
        {
            var t = Math.Min(1.0, (Environment.TickCount64 - start) / total);
            var e = 1 - ((1 - t) * (1 - t));
            BarNative.MoveTo(_hwnd, (int)Math.Round(from.X + ((target.X - from.X) * e)), (int)Math.Round(from.Y + ((target.Y - from.Y) * e)));
            if (t >= 1.0)
            {
                _slide?.Stop();
            }
        }, Dispatcher);
        _slide.Start();
    }

    // ---- commands --------------------------------------------------------------------------------------------------

    private void OnOpen(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Open);

    private void OnSave(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Save);

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        // A macro that clicks this button never starts or stops a recording.
        if (_session is { } s && !s.HandlingOwnPlayback())
        {
            s.ToggleRecordFromWindow(BarNative.Cursor());
        }
    }

    private void OnPlayStop(object sender, RoutedEventArgs e)
    {
        if (_session is not { } s)
        {
            return;
        }

        if (s.Mode is SessionMode.Playing or SessionMode.Paused)
        {
            s.Stop("Stop button");
        }
        else if (!s.HandlingOwnPlayback())
        {
            s.Play(); // a macro that clicks Play as its last action does not restart itself
        }
    }

    private void OnLoop(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Loop);

    private void OnSpeed(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Speed);

    private void OnSettings(object sender, RoutedEventArgs e) => OpenSettingsMenu();

    private void OnEditor(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Editor);

    private void OnAdvanced(object sender, RoutedEventArgs e) => RunCommand(HotkeyCommand.Advanced);

    private void OnPreferences(object sender, RoutedEventArgs e) => PreferencesRequested?.Invoke(this, EventArgs.Empty);

    private void OnDiagnostics(object sender, RoutedEventArgs e) => DiagnosticsRequested?.Invoke(this, EventArgs.Empty);

    private void OnLibrary(object sender, RoutedEventArgs e) => LibraryRequested?.Invoke(this, EventArgs.Empty);

    private void OnImportRec(object sender, RoutedEventArgs e) => ImportRecRequested?.Invoke(this, EventArgs.Empty);

    private void OnExit(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);

    private void OnCornerStop(object sender, RoutedEventArgs e) => CornerStopChanged?.Invoke(this, CornerStop);

    private void OnClicksOnly(object sender, RoutedEventArgs e) => ClicksOnlyChanged?.Invoke(this, ClicksOnly);

    private void OnKeyboardModeItem(object sender, RoutedEventArgs e) => SetKeyboardMode(KeyboardItem.IsChecked);

    private void OnMoveTo(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse<BarSpot>(tag, out var spot))
        {
            MoveToSpot(spot);
        }
    }

    private void OnLabelsOption(object sender, RoutedEventArgs e)
    {
        _settings.BarLabels = LabelsItem.IsChecked;
        ApplyLabels(_settings.BarLabels);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Labels under the icons share one visibility setting across the toolbar.
    /// The labels live inside the window, so dimming, hiding and drift (OLED protection) treat them like the icons.</summary>
    private void ApplyLabels(bool on)
    {
        Resources["Bar.LabelVisibility"] = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnIdleOption(object sender, RoutedEventArgs e)
    {
        _settings.BarDim = DimItem.IsChecked;
        _settings.BarHideAtEdge = HideItem.IsChecked;
        _idle.Settings = _idle.Settings with { Dim = _settings.BarDim, HideAtEdge = _settings.BarHideAtEdge };
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OpenSettingsMenu()
    {
        Wake();
        SettingsMenu.PlacementTarget = SettingsButton;
        SettingsMenu.IsOpen = true;
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e) => Wake();

    private void ToggleLoop()
    {
        _settings.LoopForever = !_settings.LoopForever;
        ShowLoop();
        PushOptions();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowLoop()
    {
        var on = _settings.LoopForever;
        LoopBadge.Text = Loc.Get("Bar.LoopBadge");
        LoopBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        BarProps.SetState(LoopButton, on ? "On" : string.Empty);
        var tip = Loc.Get(on ? "Bar.LoopOn" : "Bar.LoopOff");
        AutomationProperties.SetItemStatus(LoopButton, tip);
        LoopButton.ToolTip = Loc.Get("Bar.Loop") + ": " + tip + (_session?.Hotkeys.KeyOf(HotkeyCommand.Loop) is { } k ? " (" + k + ")" : string.Empty);
    }

    private void NextSpeed()
    {
        var i = Array.IndexOf(SpeedSteps, _settings.SpeedPermille);
        _settings.SpeedPermille = SpeedSteps[(i + 1) % SpeedSteps.Length];
        ShowSpeed();
        PushOptions();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSpeed()
    {
        _filling = true;
        SpeedText.Text = SpeedLabel(_settings.SpeedPermille);
        SpeedBox.SelectedIndex = Array.IndexOf(SpeedSteps, _settings.SpeedPermille);
        _filling = false;
    }

    private void OnSpeedSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || SpeedBox.SelectedIndex < 0)
        {
            return;
        }

        _settings.SpeedPermille = SpeedSteps[SpeedBox.SelectedIndex];
        ShowSpeed();
        PushOptions();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleAdvanced()
    {
        var open = !AdvancedPanel.IsVisible;
        if (open)
        {
            // The fields need typing: keyboard mode while the panel is open (the user asked for the panel, so taking focus is expected).
            _advancedKeyboard = !_keyboardMode;
            if (_advancedKeyboard)
            {
                SetKeyboardMode(true);
            }

            AdvancedPanel.Visibility = Visibility.Visible;
        }
        else
        {
            AdvancedPanel.Visibility = Visibility.Collapsed;
            if (_advancedKeyboard)
            {
                SetKeyboardMode(false);
            }
        }

        AutomationProperties.SetItemStatus(AdvancedButton, Loc.Get(open ? "Bar.Expanded" : "Bar.Collapsed"));
        BarProps.SetState(AdvancedButton, open ? "On" : string.Empty);
        if (Animate && open)
        {
            AdvancedPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, (Duration)FindResource("Motion.Normal")));
        }
    }

    private void OnAdvancedChanged(object sender, RoutedEventArgs e)
    {
        // Typed numbers count at once (TextChanged): Play or exit may come before the field loses focus.
        if (_filling || !IsInitialized)
        {
            return;
        }

        if (TryInt(LoopsBox.Text, 1, 1_000_000) is { } loops)
        {
            _settings.Loops = loops;
        }

        if (TryInt(RandomMsBox.Text, 1, 1000) is { } ms)
        {
            _settings.RandomMs = ms;
        }

        _settings.RandomOn = RandomBox.IsChecked == true;
        _settings.MouseMode = MouseModeBox.SelectedIndex switch { 1 => "desktop", 2 => "game", _ => "auto" };
        PushOptions();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PushOptions()
    {
        ShowLoop();
        ShowSpeed();
        if (_session is not { } s)
        {
            return;
        }

        s.Loops = _settings.LoopForever ? 0 : _settings.Loops;
        s.SpeedPermille = _settings.SpeedPermille;
        s.JitterUs = _settings.RandomOn ? _settings.RandomMs * 1000 : 0;
        s.RecordMouseMode = MouseModeBox.SelectedIndex switch
        {
            1 => Core.Recording.MouseRecordMode.Desktop,
            2 => Core.Recording.MouseRecordMode.Game,
            _ => null,
        };
        s.TargetWindow = TargetBox.SelectedItem is ComboBoxItem { Tag: nint h } ? h : 0;
        InWindowBox.IsEnabled = s.TargetWindow != 0; // positions inside a window need a chosen window
        if (s.TargetWindow == 0)
        {
            InWindowBox.IsChecked = false;
        }

        s.RecordInWindow = InWindowBox.IsChecked == true;
    }

    private void OnTargetsOpened(object? sender, EventArgs e)
    {
        var selected = TargetBox.SelectedItem is ComboBoxItem { Tag: nint h } ? h : 0;
        _filling = true;
        TargetBox.Items.Clear();
        TargetBox.Items.Add(new ComboBoxItem { Content = Loc.Get("Adv.Target.Front"), Tag = (nint)0 });
        foreach (var (hwnd, title) in WindowList.Visible())
        {
            TargetBox.Items.Add(new ComboBoxItem { Content = title, Tag = hwnd, ToolTip = title });
        }

        TargetBox.SelectedItem = TargetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (nint)i.Tag == selected) ?? TargetBox.Items[0];
        _filling = false;
    }

    private void OnRecentOpened(object? sender, EventArgs e)
    {
        _filling = true;
        RecentBox.Items.Clear();
        foreach (var path in RecentSource?.Invoke() ?? [])
        {
            RecentBox.Items.Add(new ComboBoxItem { Content = System.IO.Path.GetFileName(path), Tag = path, ToolTip = path });
        }

        _filling = false;
    }

    private void OnRecentSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && RecentBox.SelectedItem is ComboBoxItem { Tag: string path })
        {
            RecentRequested?.Invoke(this, path);
        }
    }

    private void OnPickPoint(object sender, RoutedEventArgs e)
    {
        ShowMessage("Adv.Clicker.Picking");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var p = BarNative.Cursor();
            ClickXBox.Text = p.X.ToString(CultureInfo.CurrentCulture);
            ClickYBox.Text = p.Y.ToString(CultureInfo.CurrentCulture);
            ClickWhereBox.SelectedIndex = 1;
            ShowMessage("Adv.Clicker.Picked", p.X.ToString(CultureInfo.CurrentCulture) + ", " + p.Y.ToString(CultureInfo.CurrentCulture));
        };
        timer.Start();
    }

    private void OnStartClicker(object sender, RoutedEventArgs e)
    {
        if (_session is not { } s)
        {
            return;
        }

        var interval = TryInt(ClickIntervalBox.Text, 1, 3_600_000);
        var times = TryInt(ClickTimesBox.Text, 0, 1_000_000);
        var fixedPoint = ClickWhereBox.SelectedIndex == 1;
        var x = TryInt(ClickXBox.Text, int.MinValue, int.MaxValue);
        var y = TryInt(ClickYBox.Text, int.MinValue, int.MaxValue);
        if (interval is null || times is null || (fixedPoint && (x is null || y is null)))
        {
            ShowMessage("State.BadNumber");
            return;
        }

        var layout = Win32MonitorSource.Current();
        PixelPoint? point = fixedPoint ? new PixelPoint(x!.Value, y!.Value) : null;
        var monitor = point is { } p ? layout.Monitors.FirstOrDefault(m => m.Bounds.Contains(p.X, p.Y)) : layout.Primary;
        if (monitor is null)
        {
            ShowMessage("State.BadNumber");
            return;
        }

        var button = ClickButtonBox.SelectedIndex switch { 1 => Core.Model.MouseButton.Right, 2 => Core.Model.MouseButton.Middle, _ => Core.Model.MouseButton.Left };
        var (macro, loops) = AutoClicker.Build(new AutoClickOptions(point, button, ClickCountBox.SelectedIndex + 1, interval.Value, times.Value), monitor);
        s.PlayGenerated(macro, loops);
    }

    private static int? TryInt(string text, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var v) && v >= min && v <= max ? v : null;
}
