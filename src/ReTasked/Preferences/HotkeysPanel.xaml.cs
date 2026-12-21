using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Interop;
using ReTasked.Core.Safety;
using ReTasked.Localization;
using ReTasked.Platform.Safety;

namespace ReTasked.Preferences;

/// <summary>The Shortcuts page: one row per command with its shortcut, typed in by pressing it. Esc cancels, Delete or Backspace turns
/// the shortcut off, rule breaks are refused with the reason, and an accepted change is applied everywhere at once and saved.</summary>
public partial class HotkeysPanel : UserControl
{
    private const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;
    private readonly Dictionary<HotkeyCommand, Button> _buttons = [];
    private HotkeySettings _keys = HotkeySettings.Default;
    private Func<HotkeySettings, IReadOnlyList<HotkeyRegistration>?> _apply = _ => null;
    private Action<bool> _suspend = _ => { };
    private Func<bool> _idle = () => true;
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
            var key = new Button { Tag = command, HorizontalContentAlignment = HorizontalAlignment.Left, MinWidth = 190 };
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
    public void Bind(HotkeySettings keys, bool repaired, Func<HotkeySettings, IReadOnlyList<HotkeyRegistration>?> apply, Action<bool> suspend, Func<bool> idle)
    {
        _keys = keys;
        _apply = apply;
        _suspend = suspend;
        _idle = idle;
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
        _suspend(true);
        ComponentDispatcher.ThreadFilterMessage += OnMessage;
        Show(null);
        Refresh();
        ((Button)sender).Focus();
    }

    /// <summary>Ends typing a shortcut; the global shortcuts always come back (focus lost, Alt+Tab, window closed).</summary>
    public void EndCapture()
    {
        if (_capturing is null)
        {
            return;
        }

        _capturing = null;
        ComponentDispatcher.ThreadFilterMessage -= OnMessage;
        _suspend(false);
        Refresh();
    }

    private void OnMessage(ref MSG msg, ref bool handled)
    {
        if (_capturing is not { } command || msg.message is not (WmKeyDown or WmSysKeyDown or WmKeyUp or WmSysKeyUp))
        {
            return;
        }

        handled = true; // nothing typed while capturing reaches a control or a menu (F10 and Alt open none)
        if (msg.message is WmKeyUp or WmSysKeyUp)
        {
            return;
        }

        var vk = (int)msg.wParam & 0xFF;
        var mods = Modifiers();
        if (vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0xE5)
        {
            return; // wait for the key that goes with the modifiers
        }

        if (vk == 0x1B && mods == HotkeyModifiers.None)
        {
            EndCapture();
            return;
        }

        Hotkey? key = vk is 0x2E or 0x08 && mods == HotkeyModifiers.None ? null : new Hotkey(vk, mods);
        EndCapture();
        Change(command, key);
    }

    private static HotkeyModifiers Modifiers()
    {
        var m = HotkeyModifiers.None;
        var k = Keyboard.Modifiers;
        if (k.HasFlag(ModifierKeys.Control))
        {
            m |= HotkeyModifiers.Control;
        }

        if (k.HasFlag(ModifierKeys.Alt))
        {
            m |= HotkeyModifiers.Alt;
        }

        if (k.HasFlag(ModifierKeys.Shift))
        {
            m |= HotkeyModifiers.Shift;
        }

        if (k.HasFlag(ModifierKeys.Windows) || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            m |= HotkeyModifiers.Win;
        }

        return m;
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        var command = (HotkeyCommand)((Button)sender).Tag;
        EndCapture();
        Change(command, HotkeySettings.Default.KeyOf(command));
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        EndCapture();
        Commit(HotkeySettings.Default with { CornerFailsafe = _keys.CornerFailsafe }, null, null);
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

        Commit(candidate, command, key);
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

    private static string Explain(HotkeyProblem p, HotkeySettings candidate)
    {
        var key = candidate.KeyOf(p.Command)?.ToString() ?? string.Empty;
        return p.Kind switch
        {
            HotkeyProblemKind.Duplicate => Format("Hotkeys.Problem.Duplicate", key, Loc.Get(NameKey(p.Other ?? p.Command))),
            HotkeyProblemKind.TypingKey => Format("Hotkeys.Problem.TypingKey", key),
            HotkeyProblemKind.StopKeyReused => Format("Hotkeys.Problem.StopKeyReused", candidate.EmergencyStop?.ToString() ?? key),
            _ => Loc.Get("Hotkeys.Problem." + p.Kind),
        };
    }

    private static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Loc.Get(key), args);
}
