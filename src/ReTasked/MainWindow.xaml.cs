using System.Windows;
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

    /// <summary>The element rendered into screenshots (the window content, without the system title bar).</summary>
    public FrameworkElement SnapshotRoot => Root;

    /// <summary>Connects the bar to the record and play session.</summary>
    public void Attach(MacroSession session)
    {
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

    private void ShowState(SessionMode mode, string? key, string? arg)
    {
        var text = key is null ? Loc.Get("State.Ready") : Loc.Get(key);
        if (arg is not null && text.Contains("{0}", StringComparison.Ordinal))
        {
            text = string.Format(System.Globalization.CultureInfo.CurrentCulture, text, arg);
        }

        StateText.Text = text;
        if (mode == SessionMode.Paused)
        {
            StateText.Text = Loc.Get("State.PausedPrefix") + " " + text;
        }
    }

    private void OnRecord(object sender, RoutedEventArgs e) => _session?.ToggleRecord();

    private void OnPlay(object sender, RoutedEventArgs e) => _session?.Play();

    private void OnStop(object sender, RoutedEventArgs e) => _session?.Stop("Stop button");
}
