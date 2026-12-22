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
using ReTasked.Core.Mapping;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Screen;
using ReTasked.Platform.Shell;
using MouseButton = ReTasked.Core.Model.MouseButton;

namespace ReTasked.Editor;

public partial class EditorWindow : Window
{
    private readonly MacroEditor _edit;
    private readonly Func<Macro, bool> _apply;
    private readonly DispatcherTimer _capture = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _picking = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly GdiPixelSource _pixels = new(); // the same reader as playback
    private readonly ResourceDictionary? _theme; // tests only; the running program has it in its own resources
    private KeyChoiceItem? _control;
    private int[] _selection = [];
    private bool _loading = true;
    private bool _applied;
    private static CultureInfo Culture => CultureInfo.CurrentCulture;
    private readonly record struct Fields(string Delay, string Hold, string First, string Second, bool Flag, int Button, KeyChoiceItem? Key,
        string Color, string Tolerance, string Timeout, int OnTimeout, string Text);
    private Fields _original;
    private Fields Current => new(Delay.Text, Hold.Text, First.Text, Second.Text, Flag.IsChecked == true,
        ButtonChoice.SelectedIndex, KeyChoice.SelectedItem as KeyChoiceItem, ColorBox.Text, ToleranceBox.Text, TimeoutBox.Text, OnTimeoutChoice.SelectedIndex, TypedText.Text);

    /// <summary>Nothing is recorded or played (set by the app): pointing a pixel reads keys in this window only then.</summary>
    public Func<bool>? CanPick { get; set; }

    /// <summary>The bar in screen pixels (set by the app), for the warning about a point under it.</summary>
    public Func<PixelRect?>? BarBounds { get; set; }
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
            MouseButtonAction b => $"{Loc.Get("Editor." + b.Button)} {State(b.Down)} {Place(b.Target)}",
            MouseMoveAction m => $"{Loc.Get("Editor.Move")} {Place(m.Target)}",
            MouseDeltaAction d => $"{Loc.Get("Editor.Delta")} ({d.Dx}, {d.Dy})",
            WheelAction w => $"{Loc.Get(w.Horizontal ? "Editor.Horizontal" : "Editor.Wheel")} {w.Delta}",
            PixelWaitAction p => string.Format(Culture, Loc.Get("Editor.Pixel.Row"), p.ColorText, p.Tolerance, p.X, p.Y, Seconds(p.TimeoutMs),
                Loc.Get(p.OnTimeout == PixelTimeoutAction.Stop ? "Editor.Pixel.ThenStop" : "Editor.Pixel.ThenContinue")),
            TypeTextAction x => string.Format(Culture, Loc.Get("Editor.Text.Row"), x.Text.Length, TypeTextAction.Visible(x.Text, 60).First() + (x.Text.Length > 60 ? "..." : "")),
            _ => MacroPreview.Describe(action),
        };
        private static string Place(MouseTarget t) => $"({t.X}, {t.Y})" + (t.InWindow is null ? "" : " " + Loc.Get("Editor.Window.Row"));
        public override string ToString() => Time + " ms  " + Description;
    }

    public EditorWindow(Macro macro, Func<Macro, bool> apply, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null) { Resources.MergedDictionaries.Add(themeResources); }
        _theme = themeResources;
        InitializeComponent();
        _edit = new MacroEditor(macro);
        _apply = apply;
        Kind.SelectedIndex = 0;
        Kind.IsEnabled = Insert.IsEnabled = !_edit.ReadOnly;
        _capture.Tick += (_, _) => EndCapture();
        _picking.Tick += (_, _) => ShowPicking();
        Deactivated += (_, _) =>
        {
            EndCapture();
            EndPick();
        };
        CaptureKey.LostKeyboardFocus += (_, _) => EndCapture();
        Closed += (_, _) =>
        {
            EndCapture();
            EndPick(); // never leave the key filter attached: it would swallow every key of the app
        };
        Refresh([0]);
    }

    private static string Ms(long us) => (us / 1000m).ToString("0.###", Culture);
    private static string Seconds(int ms) => (ms / 1000m).ToString("0.###", Culture);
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
        Simplify.IsEnabled = _edit.CanSimplify && _edit.Actions.Any(a => a is MouseMoveAction);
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
            First.IsEnabled = Second.IsEnabled = target is null or { Space: CoordSpace.Screen } or { InWindow: not null };
            FirstLabel.Text = a is WheelAction ? Loc.Get("Editor.Amount") : a is MouseDeltaAction ? "dX" : "X";
            First.Text = (a is WheelAction w ? w.Delta : a is MouseDeltaAction d ? d.Dx : a is PixelWaitAction px ? px.X : target?.X ?? 0).ToString(Culture);
            SecondLabel.Text = a is MouseDeltaAction ? "dY" : "Y";
            Second.Text = (a is MouseDeltaAction delta ? delta.Dy : a is PixelWaitAction py ? py.Y : target?.Y ?? 0).ToString(Culture);
            WindowInfo.Visibility = VisibleIf(single && target?.InWindow is not null);
            WindowInfo.Text = target?.InWindow is { } inside ? string.Format(Culture, Loc.Get("Editor.Window.Info"), inside.Window) : "";
            PixelPanel.Visibility = VisibleIf(single && a is PixelWaitAction);
            if (a is PixelWaitAction pixel)
            {
                ColorBox.Text = pixel.ColorText;
                ToleranceBox.Text = pixel.Tolerance.ToString(Culture);
                TimeoutBox.Text = Seconds(pixel.TimeoutMs);
                OnTimeoutChoice.SelectedIndex = (int)pixel.OnTimeout;
                PixelInfo.Text = PixelNotes(pixel, i);
            }
            TextPanel.Visibility = VisibleIf(single && a is TypeTextAction);
            if (a is TypeTextAction text)
            {
                TypedText.Text = text.Text;
                TextInfo.Text = (_edit.InsideHeldInput(i) ? Loc.Get("Editor.Text.Held") + Environment.NewLine + Environment.NewLine : "") + Loc.Get("Editor.Text.Hint");
            }
            bool coordinates = single && a is not (KeyAction or TypeTextAction) && !(a is MouseButtonAction && _edit.GameMode);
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
        if (target?.InWindow is { } inside)
        {
            if (Math.Abs((long)x) > WindowPoint.MaxOffset || Math.Abs((long)y) > WindowPoint.MaxOffset) { return Invalid(); }
            target = MouseTarget.ForWindow(inside with { X = x, Y = y });
        }
        else if (target is not null && (x != target.X || y != target.Y))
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
            PixelWaitAction p => BuildPixel(p, x, y, f),
            TypeTextAction => BuildText(f.Text),
            _ => null,
        };
        return (updated is not null && _edit.EditRow(_selection[0], updated, delay, hold)) || Invalid();
    }

    private TypeTextAction? BuildText(string typed)
    {
        var text = TypeTextAction.Normalise(typed);
        if (TypeTextAction.Problem(text) is null) { return new TypeTextAction(0, text); }
        TextInfo.Text = string.Format(Culture, Loc.Get("Editor.Text.Invalid"), TypeTextAction.MaxLength);
        return null;
    }

    /// <summary>The edited wait; a moved point takes the monitor it is on now and that monitor's HDR state. Null when a value is wrong.</summary>
    private PixelWaitAction? BuildPixel(PixelWaitAction p, int x, int y, Fields f)
    {
        var monitor = p.Monitor;
        var hdr = p.Hdr;
        if (x != p.X || y != p.Y)
        {
            monitor = Win32MonitorSource.Current().Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y))!;
            if (monitor is null)
            {
                PixelInfo.Text = Loc.Get("Editor.Pixel.OffMonitor");
                return null;
            }

            hdr = HdrProbe.IsOn(monitor.Id) ?? false;
        }

        if (!PixelWaitAction.TryParseColor(f.Color, out var rgb)
            || !int.TryParse(f.Tolerance, NumberStyles.Integer, Culture, out var tolerance)
            || !decimal.TryParse(f.Timeout, NumberStyles.AllowDecimalPoint, Culture, out var seconds) || seconds > 3600
            || PixelWaitAction.Problem(x, y, monitor, rgb, tolerance, (int)(seconds * 1000)) is not null)
        {
            PixelInfo.Text = Loc.Get("Editor.Pixel.Invalid");
            return null;
        }

        var onTimeout = f.OnTimeout == 1 ? PixelTimeoutAction.Continue : PixelTimeoutAction.Stop;
        return new PixelWaitAction(0, x, y, monitor, rgb, tolerance, (int)(seconds * 1000), onTimeout, hdr);
    }

    /// <summary>Warnings about one wait (held input, monitor, HDR, the bar) and the two standing hints.</summary>
    private string PixelNotes(PixelWaitAction p, int index)
    {
        var notes = new List<string>();
        if (_edit.InsideHeldInput(index))
        {
            notes.Add(Loc.Get("Editor.Pixel.Held"));
        }

        var layout = Win32MonitorSource.Current();
        var (point, problem) = PixelMapper.Resolve(p, layout);
        if (problem is not null)
        {
            notes.Add(Loc.Get("Editor.Pixel.MonitorChanged"));
        }
        else if (layout.Monitors.FirstOrDefault(m => m.Bounds.Contains(point!.Value.X, point.Value.Y)) is { } monitor
            && HdrProbe.IsOn(monitor.Id) is bool now && now != p.Hdr)
        {
            notes.Add(string.Format(Culture, Loc.Get("Editor.Pixel.HdrChanged"), Loc.Get(p.Hdr ? "Editor.Pixel.HdrOn" : "Editor.Pixel.HdrOff"),
                Loc.Get(now ? "Editor.Pixel.HdrOn" : "Editor.Pixel.HdrOff")));
        }

        if (point is { } at && BarBounds?.Invoke() is { } bar && bar.Contains(at.X, at.Y))
        {
            notes.Add(Loc.Get("Editor.Pixel.UnderBar"));
        }

        notes.Add(Loc.Get("Editor.Pixel.HoverHint"));
        notes.Add(Loc.Get("Editor.Pixel.Limits"));
        return string.Join(Environment.NewLine + Environment.NewLine, notes);
    }

    private void OnColorText(object sender, TextChangedEventArgs e) =>
        Swatch.Background = PixelWaitAction.TryParseColor(ColorBox.Text, out var rgb)
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            : null;

    private void OnTest(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(First.Text, NumberStyles.Integer, Culture, out var x) || !int.TryParse(Second.Text, NumberStyles.Integer, Culture, out var y)
            || !PixelWaitAction.TryParseColor(ColorBox.Text, out var want) || !int.TryParse(ToleranceBox.Text, NumberStyles.Integer, Culture, out var tolerance))
        {
            PixelInfo.Text = Loc.Get("Editor.Pixel.Invalid");
            return;
        }

        if (!_pixels.TryRead(x, y, out var rgb))
        {
            PixelInfo.Text = Loc.Get("Editor.Pixel.TestFailed");
            return;
        }

        var seen = $"#{rgb:X6} ({x}, {y})";
        PixelInfo.Text = string.Format(Culture, Loc.Get(PixelWaitAction.Within(want, rgb, tolerance) ? "Editor.Pixel.TestMatch" : "Editor.Pixel.TestNoMatch"), seen);
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (_picking.IsEnabled)
        {
            EndPick();
            return;
        }

        if (CanPick?.Invoke() == false)
        {
            PixelInfo.Text = Loc.Get("Editor.Pixel.NotIdle");
            return;
        }

        if (!SaveFields())
        {
            return;
        }

        ComponentDispatcher.ThreadFilterMessage += PickMessage;
        _picking.Start();
        ShowPicking();
    }

    private void ShowPicking()
    {
        var at = BarNative.Cursor();
        var seen = _pixels.TryRead(at.X, at.Y, out var rgb) ? $"#{rgb:X6} ({at.X}, {at.Y})" : $"({at.X}, {at.Y}) - {Loc.Get("Editor.Pixel.TestFailed")}";
        PixelInfo.Text = string.Format(Culture, Loc.Get("Editor.Pixel.Picking"), seen);
    }

    private void EndPick()
    {
        if (!_picking.IsEnabled)
        {
            return;
        }

        _picking.Stop();
        ComponentDispatcher.ThreadFilterMessage -= PickMessage;
    }

    /// <summary>While pointing, keys go to nothing else in this window: Enter takes the pixel under the cursor, Esc cancels.</summary>
    private void PickMessage(ref MSG msg, ref bool handled)
    {
        if (!_picking.IsEnabled || msg.message is not (0x100 or 0x101 or 0x104 or 0x105))
        {
            return;
        }

        handled = true;
        if (msg.message != 0x100)
        {
            return;
        }

        var vk = (int)msg.wParam;
        if (vk == 0x1B)
        {
            EndPick();
            LoadFields();
        }
        else if (vk == 0x0D)
        {
            var at = BarNative.Cursor();
            if (!_pixels.TryRead(at.X, at.Y, out var rgb))
            {
                PixelInfo.Text = Loc.Get("Editor.Pixel.TestFailed");
                return; // keep pointing: an unreadable pixel is never taken as a colour
            }

            EndPick();
            First.Text = at.X.ToString(Culture);
            Second.Text = at.Y.ToString(Culture);
            ColorBox.Text = $"#{rgb:X6}";
            if (SaveFields())
            {
                Status.Text = string.Format(Culture, Loc.Get("Editor.Pixel.Picked"), $"#{rgb:X6} ({at.X}, {at.Y})");
            }
        }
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
        if (_capture.IsEnabled || _picking.IsEnabled) { return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y)
        {
            History(e.Key == Key.Z);
            e.Handled = true;
        }
        else if (e.OriginalSource is TextBox box && (e.Key == Key.Escape || (e.Key == Key.Enter && box != TypedText)))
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
        // A macro that works inside a window stays there: a new point starts in the middle of the window of the nearest action before it,
        // or, in front of the first one, of the first action after it.
        var near = _edit.Actions.Take(index).Select(WindowMapper.TargetOf).LastOrDefault(t => t is not null)
            ?? _edit.Actions.Skip(index).Select(WindowMapper.TargetOf).FirstOrDefault(t => t is not null);
        if (near?.InWindow is { Window: var w })
        {
            target = MouseTarget.ForWindow(new WindowPoint(w, w.Width / 2, w.Height / 2));
        }
        MacroAction action = Kind.SelectedIndex switch
        {
            0 => new KeyAction(0, 65, 0, false, true),
            1 => new MouseMoveAction(0, target),
            2 => new MouseButtonAction(0, MouseButton.Left, true, target),
            3 => new MouseDeltaAction(0, 0, 0),
            4 => new WheelAction(0, 120, false),
            5 => NewPixelWait(monitor),
            _ => new TypeTextAction(0, Loc.Get("Editor.Text.New")),
        };
        if (_edit.Insert(index, action, 0))
        {
            Refresh([index]);
            if (action is TypeTextAction) { TypedText.Focus(); TypedText.SelectAll(); }
            else { Delay.Focus(); }
        }
        else { Status.Text = Loc.Get("State.MixedMoves"); }
    }

    private PixelWaitAction NewPixelWait(MonitorInfo monitor)
    {
        var x = monitor.Bounds.X + (monitor.Bounds.Width / 2);
        var y = monitor.Bounds.Y + (monitor.Bounds.Height / 2);
        var rgb = _pixels.TryRead(x, y, out var seen) ? seen : 0;
        return new PixelWaitAction(0, x, y, monitor, rgb, PixelWaitAction.DefaultTolerance, PixelWaitAction.DefaultTimeoutMs,
            PixelTimeoutAction.Stop, HdrProbe.IsOn(monitor.Id) ?? false);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (!SaveFields() || _selection.Length == 0) { return; }
        int index = Indices()[0];
        if (_edit.DeleteRows(_selection)) { Refresh([index]); }
        else { Status.Text = Loc.Get("Editor.KeepDelta"); }
    }

    /// <summary>Works on the selected rows when there are at least two, else on the whole macro.</summary>
    private void OnSimplify(object sender, RoutedEventArgs e)
    {
        if (!SaveFields()) { return; }
        int[]? rows = _selection.Length > 1 ? _selection : null;
        int index = Indices().FirstOrDefault();
        int before = _edit.Actions.Count;
        var window = new SimplifyWindow(before, rows?.Length, t => _edit.CountAfterSimplify(rows, t), _theme) { Owner = this };
        if (window.ShowDialog() == true && _edit.Simplify(rows, window.Tolerance))
        {
            Refresh([rows is null ? 0 : index]);
            Status.Text = string.Format(Culture, Loc.Get("Editor.Simplify.Done"), before - _edit.Actions.Count, _edit.Actions.Count);
        }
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
        EndPick();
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
