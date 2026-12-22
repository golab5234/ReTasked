using System.Globalization;
using System.IO;
using System.Windows;
using ReTasked.Core.Safety;
using ReTasked.Localization;
using ReTasked.Preferences;

namespace ReTasked.Library;

/// <summary>Sets, changes or removes the shortcut of one library macro, by pressing it. A refused key changes nothing.</summary>
public partial class ShortcutWindow : Window
{
    private readonly MacroShortcuts _shortcuts;
    private readonly string _file;
    private readonly HotkeyCapture _capture = new();

    public ShortcutWindow(MacroShortcuts shortcuts, string file, ResourceDictionary? themeResources = null)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        _shortcuts = shortcuts;
        _file = file;
        InitializeComponent();
        NameText.Text = Path.GetFileNameWithoutExtension(file);
        Refresh();
        Loaded += (_, _) => KeyButton.Focus();
        KeyButton.LostKeyboardFocus += (_, _) => _capture.End();
        Deactivated += (_, _) => _capture.End();
        Closed += (_, _) => _capture.End(); // the global shortcuts always come back
    }

    public bool Capturing => _capture.Active;

    private void Refresh()
    {
        KeyButton.Content = _capture.Active ? Loc.Get("Hotkeys.Press") : _shortcuts.Of(_file)?.ToString() ?? Loc.Get("Library.ShortcutNone");
        RemoveButton.IsEnabled = _shortcuts.Of(_file) is not null;
    }

    private void Show(string? message)
    {
        Message.Text = message ?? string.Empty;
        Message.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnKeyClick(object sender, RoutedEventArgs e)
    {
        if (_capture.Active)
        {
            _capture.End();
            return;
        }

        if (!_shortcuts.Idle())
        {
            Show(Loc.Get("Hotkeys.NotIdle"));
            return;
        }

        Show(null);
        _capture.Start(_shortcuts.Suspend, Change, Refresh);
        Refresh();
    }

    private void OnRemove(object sender, RoutedEventArgs e) => Change(null);

    /// <summary>Checks and sets a shortcut; null removes it.</summary>
    public void Change(Hotkey? key)
    {
        if (!_shortcuts.Idle())
        {
            Show(Loc.Get("Hotkeys.NotIdle"));
            return;
        }

        if (key is not { } k)
        {
            _shortcuts.Set(_file, null);
            Show(Loc.Get("Library.ShortcutRemoved"));
        }
        else if (_shortcuts.Check(_file, k, out var other) is { } problem)
        {
            Show(HotkeysPanel.Explain(problem, k.ToString(), _shortcuts.ProgramKeys().EmergencyStop?.ToString()));
        }
        else if (other is not null)
        {
            Show(Format("Hotkeys.Problem.Macro", k, Path.GetFileNameWithoutExtension(other)));
        }
        else
        {
            var result = _shortcuts.Set(_file, k);
            Show(result is { Registered: false }
                ? Format("Hotkeys.Taken", k, result.ProbableUser ?? Loc.Get("Warn.UnknownUser"))
                : Format("Library.ShortcutSaved", k));
        }

        Refresh();
    }

    private static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Loc.Get(key), args);
}
