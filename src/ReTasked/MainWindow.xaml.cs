using System.Windows;
using System.Windows.Input;
using System.Windows.Shapes;
using ReTasked.Input;
using ReTasked.Localization;

namespace ReTasked;

public partial class MainWindow : Window
{
    private MacroSession? _session;

    /// <param name="themeResources">Only for hosting without App (UI snapshot tests): the theme dictionary to use.</param>
    public MainWindow(ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
    }

    public event EventHandler? SaveRequested;

    public event EventHandler? DiagnosticsRequested;

    public event EventHandler<bool>? ClicksOnlyChanged;

    /// <summary>(mode, text) after every state change, on the UI thread: the tray mirrors the recording indicator.</summary>
    public event Action<SessionMode, string>? StateShown;

    /// <summary>The element rendered into screenshots (the window content, without the system title bar).</summary>
    public FrameworkElement SnapshotRoot => Root;

    public bool ClicksOnly
    {
        get => ClicksOnlyBox.IsChecked == true;
        set => ClicksOnlyBox.IsChecked = value;
    }

    /// <summary>Connects the bar to the record and play session.</summary>
    public void Attach(MacroSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        session.Changed += (mode, key, arg) => Dispatcher.BeginInvoke(() => ShowState(mode, key, arg));
        var failed = session.HotkeyResults.Where(r => !r.Registered).ToList();
        if (failed.Count > 0)
        {
            StateText.ToolTip = string.Join(
                Environment.NewLine,
                failed.Select(f => string.Format(System.Globalization.CultureInfo.CurrentCulture, Loc.Get("Warn.Hotkey"), f.Key, f.ProbableUser ?? Loc.Get("Warn.UnknownUser"))));
        }
    }

    /// <summary>Shows a localised message in the state line (keeps the current mode colour).</summary>
    public void ShowMessage(string key, string? arg = null) => ShowState(_session?.Mode ?? SessionMode.Idle, key, arg);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SaveRequested?.Invoke(this, EventArgs.Empty);
        }

        base.OnPreviewKeyDown(e);
    }

    private void ShowState(SessionMode mode, string? key, string? arg)
    {
        var text = key is null ? Loc.Get("State.Ready") : Loc.Get(key);
        if (arg is not null && text.Contains("{0}", StringComparison.Ordinal))
        {
            text = string.Format(System.Globalization.CultureInfo.CurrentCulture, text, arg);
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
            _ => ("Brush.State.Idle", "Icon.Idle"),
        };
        StateText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brush);
        StateIcon.SetResourceReference(Shape.StrokeProperty, brush);
        StateIcon.SetResourceReference(Path.DataProperty, icon);
        SaveButton.IsEnabled = mode != SessionMode.Recording;
        StateShown?.Invoke(mode, text);
    }

    private void OnRecord(object sender, RoutedEventArgs e) => _session?.ToggleRecord();

    private void OnPlay(object sender, RoutedEventArgs e) => _session?.Play();

    private void OnStop(object sender, RoutedEventArgs e) => _session?.Stop("Stop button");

    private void OnSave(object sender, RoutedEventArgs e) => SaveRequested?.Invoke(this, EventArgs.Empty);

    private void OnDiagnostics(object sender, RoutedEventArgs e) => DiagnosticsRequested?.Invoke(this, EventArgs.Empty);

    private void OnClicksOnly(object sender, RoutedEventArgs e) => ClicksOnlyChanged?.Invoke(this, ClicksOnly);
}
