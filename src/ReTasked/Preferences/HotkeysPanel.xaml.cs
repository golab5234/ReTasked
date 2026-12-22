using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using ReTasked.Core.Safety;
using ReTasked.Localization;
using ReTasked.Platform.Safety;

namespace ReTasked.Preferences;

/// <summary>The Shortcuts page: one row per command with its shortcut, typed in by pressing it. Esc cancels, Delete or Backspace turns
/// the shortcut off, rule breaks are refused with the reason, and an accepted change is applied everywhere at once and saved.</summary>
public partial class HotkeysPanel : UserControl
{
    private readonly HotkeyCapture _capture = new();
    private readonly Dictionary<HotkeyCommand, Button> _buttons = [];
    private HotkeySettings _keys = HotkeySettings.Default;
    private Func<HotkeySettings, IReadOnlyList<HotkeyRegistration>?> _apply = _ => null;
    private Action<bool> _suspend = _ => { };
    private Func<bool> _idle = () => true;
    private Func<IReadOnlyList<(string File, Hotkey Key)>> _macros = () => [];
    private HotkeyCommand? _capturing;

    public HotkeysPanel()
    {
        InitializeComponent();
        var row = 0;
        foreach (var (command, name) in HotkeyStore.Entries)
        {
            Rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = Loc.Get(NameKey(command)) };
            label.SetResourceReference(StyleProperty, "Text.Label");
            Grid.SetRow(label, row);
            var key = new Button { Tag = command, HorizontalContentAlignment = HorizontalAlignment.Left, MinWidth = 160 };
            key.SetResourceReference(MarginProperty, "Margin.Field");
            AutomationProperties.SetAutomationId(key, "Hotkey." + name);
            AutomationProperties.SetName(key, label.Text);
            key.Click += OnKeyClick;
            key.LostKeyboardFocus += (_, _) => EndCapture();
            Grid.SetRow(key, row);
            Grid.SetColumn(key, 1);
            var reset = new Button { Tag = command, Content = Loc.Get("Hotkeys.Reset") };
            reset.SetResourceReference(StyleProperty, "TextButton");
            AutomationProperties.SetAutomationId(reset, "HotkeyReset." + name);
            AutomationProperties.SetName(reset, Loc.Get("Hotkeys.Reset") + " " + label.Text);
            reset.Click += OnReset;
            Grid.SetRow(reset, row);
            Grid.SetColumn(reset, 2);
            Rows.Children.Add(label);
            Rows.Children.Add(key);
            Rows.Children.Add(reset);
            _buttons[command] = key;
            row++;
        }

        IsVisibleChanged += (_, _) => EndCapture();
        Unloaded += (_, _) => EndCapture();
    }

    public static string NameKey(HotkeyCommand command) => command switch
    {
        HotkeyCommand.EmergencyStop => "Intro.EmergencyStop",
        HotkeyCommand.MoveBar => "Bar.MoveNext",
        _ => "Bar." + command,
    };

    /// <param name="apply">Applies a checked configuration to the running program and saves it; returns the RegisterHotKey results (null without a session).</param>
    /// <param name="suspend">Pauses (true) and restores (false) every global shortcut while a shortcut is typed.</param>
    /// <param name="idle">Nothing is recorded or played.</param>
    /// <param name="macros">Shortcuts of library macros: a program shortcut may not take one.</param>
    public void Bind(HotkeySettings keys, bool repaired, Func<HotkeySettings, IReadOnlyList<HotkeyRegistration>?> apply, Action<bool> suspend, Func<bool> idle,
        Func<IReadOnlyList<(string File, Hotkey Key)>>? macros = null)
    {
        _keys = keys;
        _apply = apply;
        _suspend = suspend;
        _idle = idle;
        _macros = macros ?? (() => []);
        Show(repaired ? Loc.Get("Hotkeys.Repaired") : null);
        Refresh();
    }

    public HotkeySettings Keys => _keys;

    public bool Capturing => _capturing is not null;

    private void Refresh()
    {
        foreach (var (command, button) in _buttons)
        {
            button.Content = _capturing == command ? Loc.Get("Hotkeys.Press") : _keys.KeyOf(command)?.ToString() ?? Loc.Get("Hotkeys.Off");
        }

        var warnings = HotkeyRules.Warnings(_keys).Select(w => Loc.Get(w == HotkeyWarning.F12Reserved ? "Hotkeys.Warn.F12" : "Hotkeys.Warn.StopOff")).ToList();
        Warnings.Text = string.Join(Environment.NewLine, warnings);
        Warnings.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Show(string? message)
    {
        Message.Text = message ?? string.Empty;
        Message.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnKeyClick(object sender, RoutedEventArgs e)
    {
        var command = (HotkeyCommand)((Button)sender).Tag;
        if (_capturing == command)
        {
            EndCapture();
            return;
        }

        EndCapture();
        if (!_idle())
        {
            Show(Loc.Get("Hotkeys.NotIdle"));
            return;
        }

        _capturing = command;
        _capture.Start(_suspend, key => Change(command, key), () =>
        {
            _capturing = null;
            Refresh();
        });
        Show(null);
        Refresh();
        ((Button)sender).Focus();
    }

    /// <summary>Ends typing a shortcut; the global shortcuts always come back (focus lost, Alt+Tab, window closed).</summary>
    public void EndCapture() => _capture.End();

    private void OnReset(object sender, RoutedEventArgs e)
    {
        var command = (HotkeyCommand)((Button)sender).Tag;
        EndCapture();
        Change(command, HotkeySettings.Default.KeyOf(command));
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        EndCapture();
        var defaults = HotkeySettings.Default with { CornerFailsafe = _keys.CornerFailsafe };
        if (!TakesMacroKey(defaults))
        {
            Commit(defaults, null, null);
        }
    }

    /// <summary>Checks one change against all rules; a refused change leaves everything as it was.</summary>
    public void Change(HotkeyCommand command, Hotkey? key)
    {
        if (!_idle())
        {
            Show(Loc.Get("Hotkeys.NotIdle"));
            return;
        }

        var candidate = _keys.With(command, key);
        var problem = HotkeyRules.Check(candidate).FirstOrDefault(p => p.Command == command)
            ?? HotkeyRules.Check(candidate).FirstOrDefault(p => p.Other == command);
        if (problem is not null)
        {
            Show(Explain(problem, candidate));
            return;
        }

        if (!TakesMacroKey(candidate))
        {
            Commit(candidate, command, key);
        }
    }

    private bool TakesMacroKey(HotkeySettings candidate)
    {
        var macros = _macros().Where(m => HotkeyRules.MacroProblem(m.Key, _keys) is null).ToList(); // one that is off already cannot block a change
        if (HotkeyRules.MacroConflict(candidate, macros.Select(m => m.Key)) is not { } taken)
        {
            return false;
        }

        Show(Format("Hotkeys.Problem.Macro", taken, System.IO.Path.GetFileNameWithoutExtension(macros.First(m => m.Key == taken).File)));
        return true;
    }

    private void Commit(HotkeySettings candidate, HotkeyCommand? command, Hotkey? key)
    {
        var results = _apply(candidate);
        _keys = candidate;
        Refresh();
        var name = command is { } c ? Loc.Get(NameKey(c)) : null;
        var taken = results?.Where(r => !r.Registered && r.Key.Vk != Hotkey.VkF12 && (command is null || r.Command == command)).ToList() ?? [];
        if (taken.Count > 0)
        {
            Show(string.Join(Environment.NewLine, taken.Select(t => Format("Hotkeys.Taken", t.Key, t.ProbableUser ?? Loc.Get("Warn.UnknownUser")))));
        }
        else if (name is not null)
        {
            Show(key is { } k ? Format("Hotkeys.Saved", name, k) : Format("Hotkeys.SavedOff", name));
        }
        else
        {
            Show(null);
        }
    }

    private static string Explain(HotkeyProblem p, HotkeySettings candidate) =>
        Explain(p, candidate.KeyOf(p.Command)?.ToString() ?? string.Empty, candidate.EmergencyStop?.ToString());

    /// <summary>The reason why <paramref name="key"/> is refused, in the language of the interface.</summary>
    public static string Explain(HotkeyProblem p, string key, string? stopKey)
    {
        ArgumentNullException.ThrowIfNull(p);
        return p.Kind switch
        {
            HotkeyProblemKind.Duplicate => Format("Hotkeys.Problem.Duplicate", key, Loc.Get(NameKey(p.Other ?? p.Command))),
            HotkeyProblemKind.TypingKey => Format("Hotkeys.Problem.TypingKey", key),
            HotkeyProblemKind.StopKeyReused => Format("Hotkeys.Problem.StopKeyReused", stopKey ?? key),
            _ => Loc.Get("Hotkeys.Problem." + p.Kind),
        };
    }

    private static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Loc.Get(key), args);
}
