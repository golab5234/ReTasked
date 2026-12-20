using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Diagnostics;
using ReTasked.Localization;
using ReTasked.Platform.Monitors;
using MouseButton = ReTasked.Core.Model.MouseButton;

namespace ReTasked.Editor;

public partial class EditorWindow : Window
{
    private readonly MacroEditor _edit;
    private readonly Func<Macro, bool> _apply;
    private readonly DispatcherTimer _capture = new() { Interval = TimeSpan.FromSeconds(6) };
    private KeyChoiceItem? _control;
    private int[] _selection = [];
    private bool _loading = true;
    private bool _applied;
    private static CultureInfo Culture => CultureInfo.CurrentCulture;
    private readonly record struct Fields(string Delay, string Hold, string First, string Second, bool Flag, int Button, KeyChoiceItem? Key);
    private Fields _original;
    private Fields Current => new(Delay.Text, Hold.Text, First.Text, Second.Text, Flag.IsChecked == true,
        ButtonChoice.SelectedIndex, KeyChoice.SelectedItem as KeyChoiceItem);
    private bool Dirty => !_loading && _selection.Length != 0 && !_edit.ReadOnly && Current != _original;

    private sealed class Row(int number, int index, MacroAction action, bool game, long? hold)
    {
        public int Number { get; } = number;
        public int Index { get; } = index;
        public string Time => Ms(action.TimeUs);
        private string State(bool down) => hold is long duration ? $"({Ms(duration)} ms)" : Loc.Get(down ? "Editor.Down" : "Editor.Up");
        public string Description => action switch
        {
            KeyAction k => $"{Loc.Get("Editor.Key")} {new KeyChoiceItem(k.Vk, k.ScanCode, k.Extended)} {State(k.Down)}",
            MouseButtonAction b when game => $"{Loc.Get("Editor." + b.Button)} {State(b.Down)} {Loc.Get("Editor.AtCursor")}",
            MouseButtonAction b => $"{Loc.Get("Editor." + b.Button)} {State(b.Down)} ({b.Target.X}, {b.Target.Y})",
            MouseMoveAction m => $"{Loc.Get("Editor.Move")} ({m.Target.X}, {m.Target.Y})",
            MouseDeltaAction d => $"{Loc.Get("Editor.Delta")} ({d.Dx}, {d.Dy})",
            WheelAction w => $"{Loc.Get(w.Horizontal ? "Editor.Horizontal" : "Editor.Wheel")} {w.Delta}",
            _ => MacroPreview.Describe(action),
        };
        public override string ToString() => Time + " ms  " + Description;
    }

    public EditorWindow(Macro macro, Func<Macro, bool> apply, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null) { Resources.MergedDictionaries.Add(themeResources); }
        InitializeComponent();
        _edit = new MacroEditor(macro);
        _apply = apply;
        Kind.SelectedIndex = 0;
        Kind.IsEnabled = Insert.IsEnabled = !_edit.ReadOnly;
        _capture.Tick += (_, _) => EndCapture();
        Deactivated += (_, _) => EndCapture();
        CaptureKey.LostKeyboardFocus += (_, _) => EndCapture();
        Closed += (_, _) => EndCapture();
        Refresh([0]);
    }

    private static string Ms(long us) => (us / 1000m).ToString("0.###", Culture);
    private static bool Parse(string text, out long us)
    {
        us = 0;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, Culture, out var value)
            || value > long.MaxValue / 1000 || value * 1000 != decimal.Truncate(value * 1000)) { return false; }
        us = (long)(value * 1000);
        return true;
    }

    private void Refresh(int[] indices)
    {
        _loading = true;
        var game = _edit.GameMode;
        var rows = _edit.Rows.Select((r, n) => new Row(n, r.Index, _edit.Actions[r.Index], game,
            r.Paired ? _edit.Delay(r.Index + 1) : null)).ToArray();
        Timeline.ItemsSource = rows;
        var selected = new HashSet<int>(indices);
        var matches = rows.Where(r => selected.Contains(r.Index) || selected.Contains(r.Index + 1) && _edit.Rows[r.Number].Paired).ToArray();
        if (matches.Length == 0 && rows.Length > 0) { matches = [rows[^1]]; }
        if (matches.Length == rows.Length) { Timeline.SelectAll(); }
        else { Timeline.SelectRows(matches); }
        if (matches.Length > 0) { Timeline.ScrollIntoView(matches[0]); }
        LoadFields();
    }

    private int[] Indices() => _selection.Select(n => _edit.Rows[n].Index).ToArray();

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) { return; }
        var rows = Timeline.SelectedItems.Cast<Row>().ToArray();
        if (rows.Length == 0 || Dirty && !Commit())
        {
            _loading = true;
            Timeline.SelectRows(_selection.Select(i => Timeline.Items[i]).ToArray());
            _loading = false;
            return;
        }
        if (Dirty) { Refresh(rows.Select(r => r.Index).ToArray()); }
        else { LoadFields(); }
    }

    private void LoadFields()
    {
        _loading = true;
        _selection = Timeline.SelectedItems.Cast<Row>().Select(r => r.Number).Order().ToArray();
        Undo.IsEnabled = _edit.CanUndo;
        Redo.IsEnabled = _edit.CanRedo;
        Remove.IsEnabled = Apply.IsEnabled = !_edit.ReadOnly && _selection.Length > 0;
        Properties.Visibility = Apply.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = Loc.Get(_edit.ReadOnly ? "Editor.ReadOnly" : _selection.Length > 1 ? "Editor.Multiple" : "Editor.Hint");
        if (Apply.IsEnabled)
        {
            var (i, paired) = _edit.Rows[_selection[0]];
            var a = _edit.Actions[i];
            bool single = _selection.Length == 1;
            var target = Target(a);
            Delay.Text = single ? Ms(_edit.Delay(i)) : "";
            Hold.Text = paired ? Ms(_edit.Delay(i + 1)) : "0";
            Hold.Visibility = HoldLabel.Visibility = VisibleIf(single && paired);
            First.IsEnabled = Second.IsEnabled = target is null or { Space: CoordSpace.Screen };
            FirstLabel.Text = a is WheelAction ? Loc.Get("Editor.Amount") : a is MouseDeltaAction ? "dX" : "X";
            First.Text = (a is WheelAction w ? w.Delta : a is MouseDeltaAction d ? d.Dx : target?.X ?? 0).ToString(Culture);
            SecondLabel.Text = a is MouseDeltaAction ? "dY" : "Y";
            Second.Text = (a is MouseDeltaAction delta ? delta.Dy : target?.Y ?? 0).ToString(Culture);
            bool coordinates = single && a is not KeyAction && !(a is MouseButtonAction && _edit.GameMode);
            First.Visibility = FirstLabel.Visibility = VisibleIf(coordinates);
            Second.Visibility = SecondLabel.Visibility = VisibleIf(coordinates && a is not WheelAction);
            ButtonChoice.Visibility = VisibleIf(single && a is MouseButtonAction);
            ButtonChoice.SelectedIndex = a is MouseButtonAction b ? (int)b.Button : 0;
            Flag.Visibility = VisibleIf(single && !paired && a is KeyAction or MouseButtonAction or WheelAction);
            Flag.Content = Loc.Get(a is WheelAction ? "Editor.Horizontal" : "Editor.Down");
            Flag.IsChecked = a is KeyAction { Down: true } or MouseButtonAction { Down: true } or WheelAction { Horizontal: true };
            KeyChoice.Visibility = CaptureKey.Visibility = VisibleIf(single && a is KeyAction);
            if (a is KeyAction k) { Pick(new KeyChoiceItem(k.Vk, k.ScanCode, k.Extended)); }
        }
        _original = Current;
        _loading = false;
    }

    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private static MouseTarget? Target(MacroAction a) => a switch
    {
        MouseMoveAction m => m.Target,
        MouseButtonAction b => b.Target,
        _ => null,
    };

    private bool Commit()
    {
        if (!Dirty) { return true; }
        var f = Current;
        if (!Parse(f.Delay, out var delay)) { return Invalid(); }
        if (_selection.Length > 1) { return _edit.SetDelays(_selection, delay) || Invalid(); }
        if (!Parse(f.Hold, out var hold) || !int.TryParse(f.First, NumberStyles.Integer, Culture, out int x)
            || !int.TryParse(f.Second, NumberStyles.Integer, Culture, out int y)) { return Invalid(); }
        var action = _edit.Actions[_edit.Rows[_selection[0]].Index];
        var target = Target(action);
        if (target is not null && (x != target.X || y != target.Y))
        {
            // Typed pixels are screen pixels of the monitors connected now; the recorded monitor only when none of them has the point.
            var monitor = Win32MonitorSource.Current().Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y))
                ?? (target.Monitor.Bounds.Contains(x, y) ? target.Monitor : null);
            if (monitor is null) { return Invalid(); }
            target = MouseTarget.FromScreen(x, y, monitor);
        }
        MacroAction? updated = action switch
        {
            KeyAction when f.Key is { } k => new KeyAction(0, k.Vk, k.Scan, k.Extended, f.Flag),
            MouseButtonAction when f.Button >= 0 => new MouseButtonAction(0, (MouseButton)f.Button, f.Flag, target!),
            MouseMoveAction => new MouseMoveAction(0, target!),
            MouseDeltaAction => new MouseDeltaAction(0, x, y),
            WheelAction => new WheelAction(0, x, f.Flag),
            _ => null,
        };
        return (updated is not null && _edit.EditRow(_selection[0], updated, delay, hold)) || Invalid();
    }

    private bool Invalid()
    {
        Status.Text = Loc.Get("Editor.Invalid");
        return false;
    }

    private bool SaveFields()
    {
        if (!Dirty) { return true; }
        var indices = Indices();
        if (!Commit()) { return false; }
        Refresh(indices);
        return true;
    }

    private void OnFieldExit(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OriginalSource is TextBox && !Timeline.IsKeyboardFocusWithin) { SaveFields(); }
    }

    private void OnChoice(object sender, RoutedEventArgs e)
    {
        if (!_loading) { SaveFields(); }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_capture.IsEnabled) { return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            History(e.Key == Key.Z);
            e.Handled = true;
        }
        else if (e.OriginalSource is TextBox && e.Key is Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Escape) { LoadFields(); } else { SaveFields(); }
            e.Handled = true;
        }
    }

    private void OnUndo(object sender, RoutedEventArgs e) => History(true);
    private void OnRedo(object sender, RoutedEventArgs e) => History(false);

    private void History(bool undo)
    {
        if (!SaveFields()) { return; }
        int index = Indices().FirstOrDefault();
        if (undo ? _edit.Undo() : _edit.Redo()) { Refresh([index]); }
    }

    private void OnInsert(object sender, RoutedEventArgs e)
    {
        if (!SaveFields()) { return; }
        int index = 0;
        if (_selection.Length > 0)
        {
            var row = _edit.Rows[_selection[^1]];
            index = row.Index + (row.Paired ? 2 : 1);
        }
        var monitor = Win32MonitorSource.Current().Primary;
        var target = MouseTarget.FromScreen(monitor.Bounds.X + monitor.Bounds.Width / 2,
            monitor.Bounds.Y + monitor.Bounds.Height / 2, monitor);
        MacroAction action = Kind.SelectedIndex switch
        {
            0 => new KeyAction(0, 65, 0, false, true),
            1 => new MouseMoveAction(0, target),
            2 => new MouseButtonAction(0, MouseButton.Left, true, target),
            3 => new MouseDeltaAction(0, 0, 0),
            _ => new WheelAction(0, 120, false),
        };
        if (_edit.Insert(index, action, 0))
        {
            Refresh([index]);
            Delay.Focus();
        }
        else { Status.Text = Loc.Get("State.MixedMoves"); }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (!SaveFields() || _selection.Length == 0) { return; }
        int index = Indices()[0];
        if (_edit.DeleteRows(_selection)) { Refresh([index]); }
        else { Status.Text = Loc.Get("Editor.KeepDelta"); }
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (!SaveFields() || _edit.ReadOnly || _edit.Actions.Count == 0) { return; }
        if (_apply(_edit.Build()))
        {
            _applied = true;
            Close();
        }
        else { Status.Text = Loc.Get("Editor.Stale"); }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private bool ConfirmDiscard() => _applied || (!Dirty && !_edit.CanUndo)
        || MessageWindow.Show(this, Loc.Get("Editor.Discard"), Loc.Get("Editor.Title"), MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(CancelEventArgs e)
    {
        EndCapture();
        if (!ConfirmDiscard()) { e.Cancel = true; }
        base.OnClosing(e);
    }

    private void Pick(KeyChoiceItem key)
    {
        KeyChoice.ItemsSource = KeyChoiceItem.Names().Where(k => k.ToString() != key.ToString())
            .Append(key).OrderBy(k => k.ToString()).ToArray();
        KeyChoice.SelectedItem = key;
    }

    private void OnCapture(object sender, RoutedEventArgs e)
    {
        if (_capture.IsEnabled) { EndCapture(); return; }
        if (!SaveFields()) { return; }
        CaptureKey.Focus();
        ComponentDispatcher.ThreadFilterMessage += CaptureMessage;
        _capture.Start();
        CaptureChanged?.Invoke(true);
        Status.Text = Loc.Get("Editor.Listening");
    }

    private void EndCapture()
    {
        _control = null;
        if (!_capture.IsEnabled) { return; }
        _capture.Stop();
        ComponentDispatcher.ThreadFilterMessage -= CaptureMessage;
        CaptureChanged?.Invoke(false);
        Status.Text = Loc.Get("Editor.Hint");
    }

    public event Action<bool>? CaptureChanged;

    public void CaptureShortcut(int vk) => AcceptKey(new KeyChoiceItem(vk, 0, false));

    private void CaptureMessage(ref MSG msg, ref bool handled)
    {
        int message = msg.message;
        if (!_capture.IsEnabled || message is not (0x100 or 0x101 or 0x104 or 0x105)) { return; }
        handled = true;
        int vk = (int)msg.wParam;
        var lParam = msg.lParam;
        var key = KeyChoiceItem.From(vk, (int)((lParam >> 16) & 255), (lParam & 0x1000000) != 0);
        if (message is 0x101 or 0x105)
        {
            if (_control is null || key.Vk != 0xA2) { return; }
            key = _control;
        }
        else if (key.Vk == 0xA2)
        {
            // AltGr begins with a synthetic left Ctrl. Wait for right Alt or the Ctrl release.
            _control = key;
            return;
        }
        AcceptKey(key);
    }

    private void AcceptKey(KeyChoiceItem key)
    {
        if (!_capture.IsEnabled) { return; }
        EndCapture();
        _loading = true;
        Pick(key);
        _loading = false;
        SaveFields();
    }
}
