using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Diagnostics;
using ReTasked.Localization;
using ReTasked.Core.Mapping;
using ReTasked.Core.Ports;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Screen;
using ReTasked.Platform.Shell;
using ReTasked.Themes;
using MouseButton = ReTasked.Core.Model.MouseButton;

namespace ReTasked.Editor;

/// <summary>The macro editor: add a step, the steps, the details of the selected step. Neighbouring mouse moves are shown as one step
/// that can be opened; the macro itself keeps every one of them.</summary>
public partial class EditorWindow : Window
{
    private readonly MacroEditor _edit;
    private readonly Func<Macro, bool> _apply;
    private readonly DispatcherTimer _capture = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _pointing = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Action? _cancelPoint;
    private WindowRef? _pointedIn;
    private readonly DispatcherTimer _picking = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly GdiPixelSource _pixels = new(); // the same reader as playback
    private readonly ResourceDictionary? _theme; // tests only; the running program has it in its own resources
    private KeyChoiceItem? _control;
    private readonly HashSet<MacroAction> _open = new(ReferenceEqualityComparer.Instance); // the first and last action of every open movement
    private readonly Field[] _fields;
    private Row[] _rows = [];
    private int[] _heads = []; // where each step of the view begins in _rows
    private Row[] _marked = []; // the highlighted lines
    private Row[] _selection = []; // the same without the line of an open movement that has some of its points marked: they are meant then

    /// <summary>A line to come back to after an edit: the action, or its old place when the action itself is gone.</summary>
    private readonly record struct Place(MacroAction? Action, int Index, bool Point);
    private bool _loading = true;
    private bool _applied;
    private static CultureInfo Culture => CultureInfo.CurrentCulture;
    private readonly record struct Fields(string Delay, string Hold, string First, string Second, int Wheel, int Button, KeyChoiceItem? Key,
        string Color, string Tolerance, string Timeout, int OnTimeout, string Text, int Press);
    private Fields _original;
    private Fields Current => new(Delay.Text, Hold.Text, First.Text, Second.Text, WheelChoice.SelectedIndex,
        ButtonChoice.SelectedIndex, KeyChoice.SelectedItem as KeyChoiceItem, ColorBox.Text, ToleranceBox.Text, TimeoutBox.Text, OnTimeoutChoice.SelectedIndex, TypedText.Text, PressChoice.SelectedIndex);

    /// <summary>Nothing is recorded or played (set by the app): pointing a pixel reads keys in this window only then.</summary>
    public Func<bool>? CanPick { get; set; }

    /// <summary>The window chosen on the bar; 0 = none.</summary>
    public Func<nint>? ChosenWindow { get; set; }

    public IWindowSource Windows { get; init; } = new Win32WindowSource();

    /// <summary>Lets the user click a place on the screen; returns what cancels it. Tests put their own answer here.</summary>
    public Func<Action<PixelPoint?>, Action> PointAt { get; init; }

    /// <summary>The bar in screen pixels (set by the app), for the warning about a point under it.</summary>
    public Func<PixelRect?>? BarBounds { get; set; }
    private bool Dirty => !_loading && _selection.Length != 0 && !_edit.ReadOnly && Current != _original;

    /// <summary>The macro as it was when the rows were made; a row works out its texts only when it is shown.</summary>
    private sealed record Snapshot(IReadOnlyList<MacroAction> Actions, bool Game)
    {
        public long Delay(int index) => Actions[index].TimeUs - (index == 0 ? 0 : Actions[index - 1].TimeUs);
    }

    /// <summary>One line of the list. <paramref name="Rows"/> is more than one for a movement; <paramref name="Point"/> is the number of a
    /// point inside an open movement of <paramref name="Points"/> points, else 0.</summary>
    private sealed record Row(Snapshot Macro, int Step, int First, int Rows, int Index, bool Paired, bool Open, int Point, int Points)
    {
        public string Number => Point > 0 ? "" : Step.ToString(Culture);
        public bool IsGroup => Rows > 1;
        public MacroAction Action => Macro.Actions[Index];
        public MacroAction Last => Macro.Actions[Index + Rows - 1];
        public int End => Index + Rows + (Paired ? 1 : 0);
        public long Lasts => Last.TimeUs - Action.TimeUs;
        public bool HasPause => Point == 0 && Macro.Delay(Index) >= 10_000; // shorter ones cannot be noticed; the details show them all
        public string Pause => Format("Editor.Pause", Short(Macro.Delay(Index)));

        public string Icon => Action switch
        {
            KeyAction => "Key",
            TypeTextAction => "Text",
            MouseButtonAction => "Click",
            MouseMoveAction => "Move",
            WheelAction => "Wheel",
            MouseDeltaAction => "Delta",
            PixelWaitAction => "Color",
            _ => "",
        };

        public string Kind => Action switch
        {
            KeyAction => Loc.Get("Editor.Key"),
            TypeTextAction => Loc.Get("Editor.TypeText"),
            MouseButtonAction => Loc.Get("Editor.Button"),
            MouseMoveAction => Loc.Get("Editor.Move"),
            WheelAction => Loc.Get("Editor.Wheel"),
            MouseDeltaAction => Loc.Get("Editor.Delta"),
            PixelWaitAction => Loc.Get("Editor.PixelWait"),
            _ => "",
        };

        public string Description => Point > 0 ? Format("Editor.Point", Point, Points) + ": " + Position : Action switch
        {
            KeyAction k => Press("Editor.Row.Tap", "Editor.Row.Hold", "Editor.Row.Down", "Editor.Row.Up", k.Down,
                new KeyChoiceItem(k.Vk, k.ScanCode, k.Extended).ToString(), ""),
            MouseButtonAction b => Press("Editor.Row.Click", "Editor.Row.ClickHold", "Editor.Row.ButtonDown", "Editor.Row.ButtonUp", b.Down,
                Loc.Get((Paired && Hold < LongUs ? "Editor.With." : "Editor.What.") + b.Button), Macro.Game ? Loc.Get("Editor.AtCursor") : Place(b.Target)),
            MouseMoveAction => Moved("Editor.Row.Move", ((MouseMoveAction)Last).Target.X, ((MouseMoveAction)Last).Target.Y),
            MouseDeltaAction => Moved("Editor.Row.Delta", Sum(d => d.Dx), Sum(d => d.Dy)),
            WheelAction w => Format("Editor.Row.Wheel", Loc.Get("Editor.Row.Wheel." + Directions[Direction(w)]), Math.Abs((long)w.Delta)),
            PixelWaitAction p => Format("Editor.Pixel.Row", p.ColorText, p.X, p.Y, Seconds(p.TimeoutMs),
                Loc.Get(p.OnTimeout == PixelTimeoutAction.Stop ? "Editor.Pixel.ThenStop" : "Editor.Pixel.ThenContinue")),
            TypeTextAction x => Typed(x.Text),
            UnknownAction u => Format("Editor.Row.Unknown", u.Type),
            _ => Action.GetType().Name,
        };

        /// <summary>What a screen reader says for the line.</summary>
        public string Spoken => string.Join(", ", new[]
        {
            Point > 0 ? "" : Format("Editor.Spoken", Step),
            HasPause ? Format("Editor.Spoken.Pause", Short(Macro.Delay(Index))) : "",
            Description,
            IsGroup ? Format(Open ? "Editor.Spoken.Open" : "Editor.Spoken.Closed", Rows) : "",
        }.Where(t => t.Length > 0));

        private const long LongUs = 300_000; // from here on "hold", not "press"
        private long Hold => Paired ? Macro.Delay(Index + 1) : 0;
        private string Position => Action switch
        {
            MouseMoveAction m => $"({m.Target.X}, {m.Target.Y})",
            MouseDeltaAction d => $"({d.Dx}, {d.Dy})",
            _ => "",
        };

        private string Press(string tap, string hold, string down, string up, bool isDown, string what, string where) =>
            Format(!Paired ? isDown ? down : up : Hold < LongUs ? tap : hold, what, where.Length > 0 ? where : Short(Hold), Short(Hold)).TrimEnd();

        private static string Place(MouseTarget t) => Format("Editor.Row.At", t.X, t.Y) + (t.InWindow is null ? "" : " " + Loc.Get("Editor.Window.Row"));

        private string Moved(string key, long x, long y) => Format(key, x, y)
            + (Action is MouseMoveAction { Target.InWindow: not null } ? " " + Loc.Get("Editor.Window.Row") : "")
            + (Lasts >= 10_000 ? Format("Editor.Row.Lasts", Short(Lasts)) : "");

        private long Sum(Func<MouseDeltaAction, long> part)
        {
            long sum = 0;
            for (var i = Index; i < Index + Rows; i++) { sum += part((MouseDeltaAction)Macro.Actions[i]); }
            return sum;
        }

        private static string Typed(string text)
        {
            var line = text.Split('\n', 2)[0];
            var first = TypeTextAction.Visible(line, 60).FirstOrDefault() ?? "";
            return line.Length == text.Length && line.Length <= 60 ? Format("Editor.Text.Row", first) : Format("Editor.Text.RowLong", first, text.Length);
        }

        public override string ToString() => Description; // typing in the list looks for this text
    }

    private static readonly string[] Directions = ["Up", "Down", "Left", "Right"];
    private static int Direction(WheelAction w) => w.Horizontal ? w.Delta < 0 ? 2 : 3 : w.Delta < 0 ? 1 : 0;

    /// <summary>A number stays on one line with its unit.</summary>
    private static string Format(string key, params object[] values) => string.Format(Culture, Loc.Get(key).Replace("} s", "}\u00A0s", StringComparison.Ordinal), values);

    public EditorWindow(Macro macro, Func<Macro, bool> apply, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null) { Resources.MergedDictionaries.Add(themeResources); }
        _theme = themeResources;
        InitializeComponent();
        var screen = SystemParameters.WorkArea;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, screen.Width), Math.Min(MinHeight, screen.Height));
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        PointAt = done => PointWindow.Open(_theme, done);
        _fields = [DelayField, HoldField, PlaceField, ColorField, ToleranceField, TimeoutField, TextField];
        _edit = new MacroEditor(macro);
        _apply = apply;
        AddList.IsEnabled = !_edit.ReadOnly;
        _capture.Tick += (_, _) => EndCapture();
        _picking.Tick += (_, _) => ShowPicking();
        _pointing.Tick += (_, _) =>
        {
            if (CanPick?.Invoke() == false) { CancelPointing(); } // a shortcut started a macro or a recording
        };
        Deactivated += (_, _) =>
        {
            EndCapture();
            EndPick();
        };
        CaptureKey.LostKeyboardFocus += (_, _) => EndCapture();
        Loaded += (_, _) => LocSource.Instance.PropertyChanged += OnLanguage;
        Closed += (_, _) =>
        {
            LocSource.Instance.PropertyChanged -= OnLanguage;
            EndCapture();
            EndPick(); // never leave the key filter attached: it would swallow every key of the app
        };
        Refresh([default]);
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!Dirty) { Refresh(Selected()); }
    });

    private static string Ms(long us) => (us / 1000m).ToString("0.###", Culture);
    private static string Seconds(int ms) => (ms / 1000m).ToString("0.###", Culture);
    private static string Short(long us) => (us / 1_000_000m).ToString(us < 10_000_000 ? "0.##" : "0.#", Culture);
    private static bool Parse(string text, out long us)
    {
        us = 0;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, Culture, out var value)
            || value > long.MaxValue / 1000 || value * 1000 != decimal.Truncate(value * 1000)) { return false; }
        us = (long)(value * 1000);
        return true;
    }

    private Place At(Row row) => new(_edit.Identity(row.Index), row.Index, row.Point > 0);
    private Place[] Selected() => _selection.Select(At).ToArray();

    /// <summary>Where the actions of these places are now.</summary>
    private IEnumerable<(int Index, bool Point)> Now(Place[] places)
    {
        Dictionary<MacroAction, int>? all = null;
        foreach (var (action, index, point) in places)
        {
            if (action is null || (index < _edit.Actions.Count && _edit.Identity(index) == action))
            {
                yield return (index, point);
                continue;
            }
            all ??= Positions();
            yield return (all.GetValueOrDefault(action, index), point);
        }
    }

    private Dictionary<MacroAction, int> Positions()
    {
        var all = new Dictionary<MacroAction, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _edit.Actions.Count; i++) { all[_edit.Identity(i)] = i; }
        return all;
    }

    private void Refresh(Place[] keep)
    {
        EndPick(); // it belongs to the step that was selected
        _loading = true;
        var focused = Timeline.IsKeyboardFocusWithin;
        var macro = new Snapshot(_edit.Actions, _edit.GameMode);
        var rows = new List<Row>(_edit.View.Count);
        var heads = new List<int>(_edit.View.Count);
        foreach (var (row, count) in _edit.View)
        {
            var (index, paired) = _edit.Rows[row];
            var open = count > 1 && IsOpen(index, count);
            heads.Add(rows.Count);
            rows.Add(new Row(macro, heads.Count, row, count, index, paired, open, 0, count));
            if (!open) { continue; }
            SetOpen(index, count, true); // the ends may be new
            for (var n = 0; n < count; n++) { rows.Add(new Row(macro, heads.Count, row + n, 1, index + n, false, false, n + 1, count)); }
        }
        (_rows, _heads) = ([.. rows], [.. heads]);
        Timeline.ItemsSource = _rows;
        var selected = _rows.Length == 0 ? [] : Now(keep).Select(k => Find(k.Index, k.Point)).Distinct().Order().ToArray();
        if (selected.Length == _rows.Length) { Timeline.SelectAll(); }
        else { Timeline.SelectRows(selected.Select(i => _rows[i])); }
        if (selected.Length > 0)
        {
            Timeline.ScrollIntoView(_rows[selected[0]]);
            if (focused)
            {
                Timeline.UpdateLayout();
                (Timeline.ItemContainerGenerator.ContainerFromIndex(selected[0]) as ListBoxItem)?.Focus();
            }
        }
        LoadFields();
    }

    private bool IsOpen(int index, int count) => _open.Contains(_edit.Identity(index)) || _open.Contains(_edit.Identity(index + count - 1));

    private void SetOpen(int index, int count, bool open)
    {
        foreach (var end in new[] { _edit.Identity(index), _edit.Identity(index + count - 1) })
        {
            if (open) { _open.Add(end); } else { _open.Remove(end); }
        }
    }

    /// <summary>The line of an action: its own one for a point of an open movement, else the step it belongs to.</summary>
    private int Find(int index, bool point)
    {
        int low = 0, high = _heads.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_rows[_heads[middle]].Index <= index) { low = middle; } else { high = middle - 1; }
        }
        var head = _rows[_heads[low]];
        return _heads[low] + (point && head.Open ? Math.Clamp(index - head.Index, 0, head.Rows - 1) + 1 : 0);
    }

    /// <summary>The rows of the macro behind the selected lines.</summary>
    private int[] CoreRows() => _selection.SelectMany(r => Enumerable.Range(r.First, r.Rows)).ToArray();

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) { return; }
        EndPick();
        var rows = Timeline.SelectedItems.Cast<Row>().ToArray();
        var keep = Dirty ? rows.Select(At).ToArray() : [];
        if (rows.Length == 0 || (Dirty && !Commit()))
        {
            _loading = true;
            Timeline.SelectRows(_marked);
            _loading = false;
            UpdateState();
            return;
        }
        if (Dirty) { Refresh(keep); }
        else { LoadFields(); }
    }

    private void LoadFields()
    {
        _loading = true;
        _marked = Timeline.SelectedItems.Cast<Row>().OrderBy(r => r.Index).ThenBy(r => r.Point).ToArray();
        _selection = _marked.Where((r, i) => !(r.Open && i + 1 < _marked.Length && _marked[i + 1].Step == r.Step)).ToArray();
        ShowErrors([], false);
        Undo.IsEnabled = _edit.CanUndo;
        Redo.IsEnabled = _edit.CanRedo;
        Simplify.IsEnabled = _edit.CanSimplify && _edit.Actions.Any(a => a is MouseMoveAction);
        Remove.IsEnabled = !_edit.ReadOnly && _selection.Length > 0;
        Properties.Visibility = VisibleIf(Remove.IsEnabled);
        var single = _selection.Length == 1 ? _selection[0] : null;
        DetailsTitle.Text = single is null
            ? _selection.Length == 0 ? Loc.Get("Editor.Details.None") : Format("Editor.Details.Several", _selection.Length)
            : single.Point > 0 ? Format("Editor.Point", single.Point, single.Points) : Format("Editor.Details", single.Step);
        DetailsKind.Text = single?.Kind ?? Loc.Get(_selection.Length == 0 ? "Editor.Details.Empty" : "Editor.Details.SeveralHelp");
        DetailsKind.Visibility = VisibleIf(DetailsKind.Text.Length > 0);
        if (Remove.IsEnabled) { LoadStep(single); }
        _original = Current;
        _loading = false;
        UpdateState();
    }

    /// <summary>Shows the fields that belong to this step and only those; null = several steps, which share only the pause.</summary>
    private void LoadStep(Row? step)
    {
        var group = step is { IsGroup: true };
        var a = step is null || group ? null : step.Action;
        var target = a is null ? null : Target(a);
        Delay.Text = step is null ? "" : Ms(_edit.Delay(step.Index));
        Hold.Text = step is { Paired: true } ? Ms(_edit.Delay(step.Index + 1)) : "0";
        HoldField.Visibility = VisibleIf(step is { Paired: true });
        StartInfo.Visibility = VisibleIf(step is not null);
        StartInfo.Text = step is null ? "" : Format("Editor.Details.Start", (step.Action.TimeUs / 1_000_000m).ToString("0.###", Culture));

        GroupPanel.Visibility = VisibleIf(group);
        if (group)
        {
            GroupInfo.Text = Format("Editor.Group", step!.Rows, Short(step.Lasts));
            ShowPoints.Content = Loc.Get(step.Open ? "Editor.Collapse" : "Editor.Expand");
        }

        var press = a is null ? null : _edit.Press(step!.First);
        PressField.Visibility = VisibleIf(press is not null);
        PressChoice.SelectedIndex = press is null ? -1 : (int)press;
        PressTap.IsEnabled = press is not null && _edit.CanTap(step!.First);
        PressField.Help = press switch
        {
            MacroEditor.PressKind.Down => Loc.Get("Editor.Press.DownHelp"),
            MacroEditor.PressKind.Up => Loc.Get("Editor.Press.UpHelp"),
            _ => null,
        };

        KeyPanel.Visibility = VisibleIf(a is KeyAction);
        if (a is KeyAction k) { Pick(new KeyChoiceItem(k.Vk, k.ScanCode, k.Extended)); }
        ButtonField.Visibility = VisibleIf(a is MouseButtonAction);
        ButtonChoice.SelectedIndex = a is MouseButtonAction b ? (int)b.Button : 0;
        WheelField.Visibility = VisibleIf(a is WheelAction);
        WheelChoice.SelectedIndex = a is WheelAction turned ? Direction(turned) : 0;
        LoadPlace(a, target);

        PickPanel.Visibility = PixelPanel.Visibility = PixelInfo.Visibility = VisibleIf(a is PixelWaitAction);
        ShowResult("");
        if (a is PixelWaitAction pixel)
        {
            ColorBox.Text = pixel.ColorText;
            ToleranceBox.Text = pixel.Tolerance.ToString(Culture);
            TimeoutBox.Text = Seconds(pixel.TimeoutMs);
            TimeoutField.Help = Format("Editor.Pixel.Timeout.Help", Seconds(PixelWaitAction.MinTimeoutMs));
            OnTimeoutChoice.SelectedIndex = (int)pixel.OnTimeout;
            PixelInfo.Text = PixelNotes(pixel, step!.Index);
        }

        TextPanel.Visibility = VisibleIf(a is TypeTextAction);
        if (a is TypeTextAction text)
        {
            TypedText.Text = text.Text;
            TextInfo.Text = (_edit.InsideHeldInput(step!.Index) ? Loc.Get("Editor.Text.Held") + Environment.NewLine + Environment.NewLine : "") + Loc.Get("Editor.Text.Hint");
        }
    }

    private void LoadPlace(MacroAction? a, MouseTarget? target)
    {
        var atCursor = a is MouseButtonAction && _edit.GameMode;
        var inside = target?.InWindow;
        PlaceField.Visibility = VisibleIf(!atCursor && a is MouseMoveAction or MouseButtonAction or MouseDeltaAction or WheelAction or PixelWaitAction);
        PlaceInfo.Visibility = VisibleIf(atCursor);
        PlaceInfo.Text = Loc.Get("Editor.Game.Help");
        WindowInfo.Visibility = VisibleIf(!atCursor && inside is not null);
        WindowInfo.Text = inside is null ? "" : Format("Editor.Window.Info", inside.Window);
        First.IsEnabled = Second.IsEnabled = target is null or { Space: CoordSpace.Screen } or { InWindow: not null };
        PointButton.Visibility = VisibleIf(target is not null);
        PointButton.IsEnabled = First.IsEnabled;
        FirstLabel.Visibility = SecondPanel.Visibility = VisibleIf(a is not WheelAction);
        var (header, help, first, second, x, y) = a switch
        {
            WheelAction w => ("Editor.Wheel.Amount", "Editor.Wheel.Help", null, null, Math.Abs((long)w.Delta), 0L),
            MouseDeltaAction d => ("Editor.Offset", "Editor.Delta.Help", "Editor.Dx", "Editor.Dy", d.Dx, d.Dy),
            PixelWaitAction p => ("Editor.Place", "Editor.Place.Help", "Editor.X", "Editor.Y", p.X, p.Y),
            _ => (inside is null ? "Editor.Place" : "Editor.Place.Window", inside is null ? "Editor.Place.PointHelp" : null, "Editor.X", "Editor.Y", target?.X ?? 0L, target?.Y ?? 0L),
        };
        PlaceField.Header = Loc.Get(header);
        PlaceField.Help = help is null ? null : Loc.Get(help);
        PlaceField.Label(FirstLabel, First, first is null ? "" : Loc.Get(first));
        PlaceField.Label(SecondLabel, Second, second is null ? "" : Loc.Get(second));
        First.Text = x.ToString(Culture);
        Second.Text = y.ToString(Culture);
    }

    /// <summary>The bottom line: does the macro have all the changes, and what to do next.</summary>
    private void UpdateState()
    {
        var changed = _edit.CanUndo || Dirty;
        var wrong = _fields.Any(f => f.Error is not null);
        var state = _edit.ReadOnly ? "ReadOnly" : wrong ? "Wrong" : _edit.Actions.Count == 0 ? "NoSteps" : changed ? "Changed" : "Same";
        var title = Loc.Get("Editor.State." + state);
        if (StateTitle.Text != title)
        {
            StateTitle.Text = title;
            Field.Announce(StateTitle);
        }
        Status.Text = state switch
        {
            "ReadOnly" => Loc.Get("Editor.ReadOnly"),
            "NoSteps" => "",
            _ => Loc.Get("Editor.State." + state + "Help"),
        };
        StateDot.SetResourceReference(IconView.ForegroundProperty, state is "Wrong" or "NoSteps" ? "Brush.State.Recording" : state == "Changed" ? "Brush.State.Paused" : "Brush.Text.Secondary");
        Apply.IsEnabled = state == "Changed";
        Reject.Content = Loc.Get(changed ? "Editor.Reject" : "Editor.Close");
    }

    /// <summary>What has just happened, in place of the standing hint.</summary>
    private void Say(string text)
    {
        Status.Text = text;
        Field.Announce(Status);
    }

    private void ShowResult(string text)
    {
        PixelResult.Text = text;
        PixelResult.Visibility = VisibleIf(text.Length > 0);
        if (!_picking.IsEnabled) { Field.Announce(PixelResult); } // the live text while pointing changes 20 times a second
    }

    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private static MouseTarget? Target(MacroAction a) => a switch
    {
        MouseMoveAction m => m.Target,
        MouseButtonAction b => b.Target,
        _ => null,
    };

    /// <param name="typing">True: only errors that are already shown are looked at again, so that nothing turns red in the middle of a number.</param>
    private void ShowErrors(Dictionary<Field, (string Text, Control? At)> wrong, bool typing)
    {
        Field? first = null;
        foreach (var field in _fields)
        {
            var found = wrong.TryGetValue(field, out var error) && !(typing && field.Error is null);
            if (found) { first ??= field; }
            field.Wrong = found ? error.At : null;
            field.Error = found ? error.Text : null;
        }
        if (!typing) { first?.BringIntoView(); }
    }

    private void OnTyping(object sender, TextChangedEventArgs e)
    {
        if (_loading) { return; }
        if (_fields.Any(f => f.Error is not null)) { Read(true, out _, out _, out _); }
        UpdateState();
    }

    private bool Commit()
    {
        if (!Dirty) { return true; }
        if (!Read(false, out var action, out var delay, out var hold)) { return false; }
        var f = Current;
        var done = f with { Press = _original.Press } == _original ? true : action is null ? _edit.SetDelays(_selection.Select(r => r.First), delay) : _edit.EditRow(_selection[0].First, action, delay, hold);
        if (!done) { ShowErrors(new() { [DelayField] = (Loc.Get("Editor.Error.Long"), null) }, false); }
        else if (f.Press != _original.Press) { _edit.SetPress(_selection[0].First, (MacroEditor.PressKind)f.Press); }
        return done;
    }

    /// <summary>Reads the fields and says at each wrong one what to type. The action is null when only the pause can be changed here.</summary>
    private bool Read(bool typing, out MacroAction? action, out long delay, out long hold)
    {
        var wrong = new Dictionary<Field, (string Text, Control? At)>();
        var f = Current;
        var example = 12.5m.ToString(Culture);
        if (!Parse(f.Delay, out delay)) { wrong[DelayField] = (Format("Editor.Error.Time", example), null); }
        if (!Parse(f.Hold, out hold)) { wrong[HoldField] = (Format("Editor.Error.Time", example), null); }
        action = _selection is [{ IsGroup: false } step] ? ReadAction(step.Action, f, wrong) : null;
        ShowErrors(wrong, typing);
        return wrong.Count == 0;
    }

    private MacroAction? ReadAction(MacroAction action, Fields f, Dictionary<Field, (string Text, Control? At)> wrong)
    {
        switch (action)
        {
            case KeyAction k:
                return f.Key is { } key ? new KeyAction(0, key.Vk, key.Scan, key.Extended, k.Down) : action;
            case TypeTextAction:
                var text = TypeTextAction.Normalise(f.Text);
                if (TypeTextAction.Problem(text) is null) { return new TypeTextAction(0, text); }
                wrong[TextField] = (Format("Editor.Text.Invalid", TypeTextAction.MaxLength), null);
                return null;
            case WheelAction:
                var back = f.Wheel is 1 or 2;
                if (long.TryParse(f.First, NumberStyles.Integer, Culture, out var amount) && amount >= 0 && amount <= int.MaxValue + (back ? 1L : 0))
                {
                    return new WheelAction(0, (int)(back ? -amount : amount), f.Wheel > 1);
                }
                wrong[PlaceField] = (Format("Editor.Error.Amount", int.MaxValue), First);
                return null;
        }

        var rightX = int.TryParse(f.First, NumberStyles.Integer, Culture, out var x);
        var rightY = int.TryParse(f.Second, NumberStyles.Integer, Culture, out var y);
        if (!rightX || !rightY) { wrong[PlaceField] = (Loc.Get("Editor.Error.Whole"), rightX ? Second : rightY ? First : null); }
        if (action is PixelWaitAction p) { return ReadPixel(p, x, y, f, wrong); }
        if (!rightX || !rightY) { return null; }
        if (action is MouseDeltaAction) { return new MouseDeltaAction(0, x, y); }
        if (Target(action) is not { } target || ReadPlace(target, x, y, wrong) is not { } place) { return null; }
        return action is MouseButtonAction b ? new MouseButtonAction(0, (MouseButton)f.Button, b.Down, place) : new MouseMoveAction(0, place);
    }

    private MouseTarget? ReadPlace(MouseTarget target, int x, int y, Dictionary<Field, (string Text, Control? At)> wrong)
    {
        if (target.InWindow is { } inside)
        {
            if (Math.Abs((long)x) <= WindowPoint.MaxOffset && Math.Abs((long)y) <= WindowPoint.MaxOffset)
            {
                return MouseTarget.ForWindow(new WindowPoint(_pointedIn ?? inside.Window, x, y));
            }
            wrong[PlaceField] = (Format("Editor.Error.Offset", WindowPoint.MaxOffset), null);
            return null;
        }
        if (x == target.X && y == target.Y) { return target; }
        // Typed pixels are screen pixels of the monitors connected now; the recorded monitor only when none of them has the point.
        var monitor = Win32MonitorSource.Current().Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y))
            ?? (target.Monitor.Bounds.Contains(x, y) ? target.Monitor : null);
        if (monitor is not null) { return MouseTarget.FromScreen(x, y, monitor); }
        wrong[PlaceField] = (Loc.Get("Editor.Error.Place"), null);
        return null;
    }

    /// <summary>The edited wait; a moved point takes the monitor it is on now and that monitor's HDR state.</summary>
    private PixelWaitAction? ReadPixel(PixelWaitAction p, int x, int y, Fields f, Dictionary<Field, (string Text, Control? At)> wrong)
    {
        var monitor = p.Monitor;
        var hdr = p.Hdr;
        if (!wrong.ContainsKey(PlaceField) && (x != p.X || y != p.Y))
        {
            monitor = Win32MonitorSource.Current().Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y)) ?? monitor;
            if (!monitor.Bounds.Contains(x, y)) { wrong[PlaceField] = (Loc.Get("Editor.Error.Place"), null); }
            else { hdr = HdrProbe.IsOn(monitor.Id) ?? false; }
        }
        if (!PixelWaitAction.TryParseColor(f.Color, out var rgb)) { wrong[ColorField] = (Loc.Get("Editor.Error.Color"), null); }
        if (!int.TryParse(f.Tolerance, NumberStyles.Integer, Culture, out var tolerance) || tolerance is < 0 or > 255)
        {
            wrong[ToleranceField] = (Loc.Get("Editor.Error.Tolerance"), null);
        }
        if (!decimal.TryParse(f.Timeout, NumberStyles.AllowDecimalPoint, Culture, out var seconds)
            || seconds * 1000 is < PixelWaitAction.MinTimeoutMs or > PixelWaitAction.MaxTimeoutMs)
        {
            wrong[TimeoutField] = (Format("Editor.Error.Timeout", Seconds(PixelWaitAction.MinTimeoutMs)), null);
        }
        if (wrong.Count > 0) { return null; }
        if (PixelWaitAction.Problem(x, y, monitor, rgb, tolerance, (int)(seconds * 1000)) is not null)
        {
            wrong[PlaceField] = (Loc.Get("Editor.Error.Place"), null);
            return null;
        }
        return new PixelWaitAction(0, x, y, monitor, rgb, tolerance, (int)(seconds * 1000), f.OnTimeout == 1 ? PixelTimeoutAction.Continue : PixelTimeoutAction.Stop, hdr);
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
            ? new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            : null;

    private void OnTest(object sender, RoutedEventArgs e)
    {
        if (!Read(false, out var action, out _, out _) || action is not PixelWaitAction { X: var x, Y: var y, Rgb: var want, Tolerance: var tolerance })
        {
            UpdateState();
            return;
        }

        if (!_pixels.TryRead(x, y, out var rgb))
        {
            ShowResult(Loc.Get("Editor.Pixel.TestFailed"));
            return;
        }

        var seen = $"#{rgb:X6} ({x}, {y})";
        ShowResult(Format(PixelWaitAction.Within(want, rgb, tolerance) ? "Editor.Pixel.TestMatch" : "Editor.Pixel.TestNoMatch", seen));
    }

    private void OnPoint(object sender, RoutedEventArgs e)
    {
        if (_cancelPoint is not null) { return; }
        if (CanPick?.Invoke() == false)
        {
            Say(Loc.Get("Editor.Pixel.NotIdle"));
            return;
        }

        (First.Text, Second.Text) = (_original.First, _original.Second); // whatever was typed there is about to be replaced
        if (!SaveFields() || _selection is not [{ IsGroup: false } step] || Target(step.Action) is not { } target) { return; }
        nint handle = 0;
        if (target.InWindow is { } inside)
        {
            handle = FindWindow(inside.Window);
            if (handle == 0) { return; }
            WindowList.BringToFront(handle);
        }

        _cancelPoint = PointAt(at => Pointed(at, handle, target.InWindow?.Window));
        _pointing.Start();
        Hide();
    }

    /// <summary>The open window of a position, found as playback finds it; says why there is none.</summary>
    private nint FindWindow(WindowRef window)
    {
        var chosen = ChosenWindow?.Invoke() ?? 0;
        var found = WindowMapper.Find([window], chosen, Windows);
        if (found.Mapper is null && chosen != 0) { found = WindowMapper.Find([window], 0, Windows); }
        if (found.Mapper is null) { Say(Format(found.ProblemKey!, found.Window!)); }
        return found.Mapper?.First ?? 0;
    }

    private void Pointed(PixelPoint? at, nint handle, WindowRef? window)
    {
        if (_cancelPoint is null) { return; } // this window is closing
        _cancelPoint = null;
        _pointing.Stop();
        // Before the editor is back: it may cover the place.
        var view = handle != 0 && at is { } p && Windows.Reaches(handle, p) ? Windows.View(handle) : null;
        Show();
        Activate();
        PointButton.Focus();
        if (at is not { } point) { return; }
        if (window is not null)
        {
            var now = view is null ? null : window with { Width = view.Width, Height = view.Height, Dpi = WindowMapper.DpiAt(view, Win32MonitorSource.Current()) };
            if (now is null || now.Problem() is not null)
            {
                Say(Format("Editor.Place.Outside", window.ShortName));
                return;
            }

            _pointedIn = now;
            point = new PixelPoint(point.X - view!.Origin.X, point.Y - view.Origin.Y);
        }

        First.Text = point.X.ToString(Culture);
        Second.Text = point.Y.ToString(Culture);
        var saved = SaveFields();
        _pointedIn = null;
        if (saved) { Say(Format("Editor.Place.Pointed", point.X, point.Y)); }
    }

    /// <summary>Ends pointing at a place without a result; the editor is on the screen again.</summary>
    public void CancelPointing() => _cancelPoint?.Invoke();

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (_picking.IsEnabled)
        {
            EndPick();
            return;
        }

        if (CanPick?.Invoke() == false)
        {
            ShowResult(Loc.Get("Editor.Pixel.NotIdle"));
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
        ShowResult(Format("Editor.Pixel.Picking", seen));
    }

    private void EndPick()
    {
        if (!_picking.IsEnabled)
        {
            return;
        }

        _picking.Stop();
        ComponentDispatcher.ThreadFilterMessage -= PickMessage;
        ShowResult("");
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
                ShowResult(Loc.Get("Editor.Pixel.TestFailed"));
                return; // keep pointing: an unreadable pixel is never taken as a colour
            }

            EndPick();
            First.Text = at.X.ToString(Culture);
            Second.Text = at.Y.ToString(Culture);
            ColorBox.Text = $"#{rgb:X6}";
            if (SaveFields())
            {
                ShowResult(Format("Editor.Pixel.Picked", $"#{rgb:X6} ({at.X}, {at.Y})"));
            }
        }
    }

    private bool SaveFields()
    {
        if (!Dirty) { return true; }
        var keep = Selected();
        if (!Commit())
        {
            UpdateState();
            return false;
        }
        Refresh(keep);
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

    /// <summary>The arrow keys run through the choices; only the one that is left there counts, because each one rebuilds the hold.</summary>
    private void OnPress(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) { return; }
        if (PressChoice.IsKeyboardFocusWithin || PressChoice.IsDropDownOpen) { UpdateState(); } else { SaveFields(); }
    }

    private void OnPressDone(object? sender, EventArgs e) => SaveFields();

    private void OnPressLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!PressChoice.IsKeyboardFocusWithin && !PressChoice.IsDropDownOpen && !Timeline.IsKeyboardFocusWithin) { SaveFields(); }
    }

    /// <summary>Opens or closes a movement: from the arrow in the list or the button in the details.</summary>
    private void OnExpand(object sender, RoutedEventArgs e)
    {
        var index = ((FrameworkElement)sender).Tag is Row row ? row.Index : _selection[0].Index;
        if (SaveFields()) { Toggle(index); }
    }

    private void Toggle(int index)
    {
        var step = _rows[Find(index, false)];
        SetOpen(step.Index, step.Rows, !step.Open);
        Refresh([new(null, step.Index, false)]);
    }

    private void OnTimelineKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || _selection is not [var row] || e.Key is not (Key.Left or Key.Right)) { return; }
        if (row.IsGroup && row.Open == (e.Key == Key.Left))
        {
            if (SaveFields()) { Toggle(row.Index); }
            e.Handled = true;
        }
        else if (row.Point > 0 && e.Key == Key.Left)
        {
            if (SaveFields()) { Refresh([new(null, row.Index, false)]); }
            e.Handled = true;
        }
    }

    /// <summary>In a small window the explanations and the words on three buttons (they stay as tooltips) give way to the three columns.</summary>
    private void OnLayoutSize(object sender, SizeChangedEventArgs e)
    {
        var low = e.NewSize.Height < 460;
        var narrow = e.NewSize.Width < 860;
        foreach (var text in new[] { AddHelp, AddKeyboard, AddMouse, AddWait, StepsHelp, SimplifyHelp, UndoText, RedoText, RemoveText }) { text.Visibility = VisibleIf(!low); }
        foreach (var button in AddList.Children.OfType<Button>())
        {
            button.MinHeight = low ? 26 : 32;
            button.Margin = new Thickness(0, 0, 0, low ? 2 : 6);
        }
        foreach (var button in Tools.Children.OfType<Button>().Append(Simplify))
        {
            button.MinHeight = low ? 26 : 32;
            if (button == Simplify) { continue; }
            button.Padding = new Thickness(low ? 8 : 10, 0, low ? 0 : 10, 0); // the icon brings its own gap to the right
            button.Margin = new Thickness(0, low ? 0 : 2, low ? 4 : 8, low ? 0 : 2);
        }
        SimplifyLine.Margin = new Thickness(12, low ? 0 : 4, 4, low ? 0 : 4);
        Root.Margin = new Thickness(low ? 8 : 12);
        AddPanel.Margin = StepsPanel.Margin = new Thickness(0, 0, low ? 6 : 10, 0);
        Properties.Margin = new Thickness(narrow ? 8 : 12, 10, narrow ? 8 : 12, 0);
        StepsColumn.Width = new GridLength(e.NewSize.Width < 640 ? 1 : narrow ? 1.15 : 1.75, GridUnitType.Star);
        var below = narrow && !low;
        Grid.SetRow(Tools, below ? 1 : 0);
        Grid.SetColumn(Tools, below ? 0 : 1);
        Grid.SetColumnSpan(Tools, below ? 2 : 1);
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
        else if (e.Key == Key.Enter && PressChoice.IsKeyboardFocusWithin && !PressChoice.IsDropDownOpen)
        {
            SaveFields();
            e.Handled = true;
        }
        else if (e.OriginalSource is TextBox box && (e.Key == Key.Escape || (e.Key == Key.Enter && box != TypedText)))
        {
            if (e.Key == Key.Escape) { LoadFields(); } else { SaveFields(); box.SelectAll(); }
            e.Handled = true;
        }
    }

    private void OnUndo(object sender, RoutedEventArgs e) => History(true);
    private void OnRedo(object sender, RoutedEventArgs e) => History(false);

    private void History(bool undo)
    {
        if (!SaveFields()) { return; }
        var keep = Selected();
        if (undo ? _edit.Undo() : _edit.Redo()) { Refresh(keep.Length == 0 ? [default] : keep[..1]); }
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (!SaveFields()) { return; }
        var after = _selection.LastOrDefault();
        var index = after?.End ?? 0;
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
        // A move that is added next to a movement is a step of its own, unless one of its points is selected.
        var apart = after is not { Point: > 0 };
        var done = sender == AddKey ? _edit.InsertPress(index, new KeyAction(0, 65, 0, false, true), 0)
            : sender == AddButton ? _edit.InsertPress(index, new MouseButtonAction(0, MouseButton.Left, true, target), 0)
            : sender == AddMove ? _edit.Insert(index, new MouseMoveAction(0, target), 0, apart)
            : sender == AddDelta ? _edit.Insert(index, new MouseDeltaAction(0, 0, 0), 0, apart)
            : sender == AddWheel ? _edit.Insert(index, new WheelAction(0, 120, false), 0)
            : sender == AddColor ? _edit.Insert(index, NewPixelWait(monitor), 0)
            : _edit.Insert(index, new TypeTextAction(0, Loc.Get("Editor.Text.New")), 0);
        if (!done)
        {
            Say(Loc.Get("Editor.Mixed"));
            return;
        }
        Refresh([new(null, index, !apart)]);
        // Straight to what the new step needs first.
        UpdateLayout(); // a field that was hidden until now cannot take the focus before this
        Control next = sender == AddKey ? KeyChoice : sender == AddMove || (sender == AddButton && PlaceField.Visibility == Visibility.Visible) ? PointButton : sender == AddButton ? ButtonChoice : sender == AddColor ? PickButton : sender == AddTyped ? TypedText : First;
        next.Focus();
        (next as TextBox)?.SelectAll();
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
        var rows = CoreRows();
        var chosen = rows.Sum(r => _edit.Rows[r].Paired ? 2 : 1);
        var before = _edit.Actions.Count;
        var next = Enumerable.Range(_selection[0].Index, before - _selection[0].Index).Select(_edit.Identity).ToArray();
        var point = _selection[0].Point > 0;
        if (!_edit.DeleteRows(rows))
        {
            Say(Loc.Get("Editor.KeepDelta"));
            return;
        }
        var left = Positions();
        var stay = next.FirstOrDefault(left.ContainsKey); // the first step after the deleted ones, else the last step
        Refresh([new(null, stay is null ? _edit.Actions.Count : left[stay], point)]);
        if (before - _edit.Actions.Count > chosen) { Say(Loc.Get("Editor.Partner")); }
    }

    /// <summary>Works on the selected steps when there are at least two, else on the whole macro.</summary>
    private void OnSimplify(object sender, RoutedEventArgs e)
    {
        if (!SaveFields()) { return; }
        int[]? rows = _selection.Length > 1 ? CoreRows() : null;
        var keep = rows is null ? default : Selected()[0];
        int before = _edit.Actions.Count;
        var window = new SimplifyWindow(before, rows is null ? null : _selection.Length, t => _edit.CountAfterSimplify(rows, t), _theme) { Owner = this };
        if (window.ShowDialog() == true && _edit.Simplify(rows, window.Tolerance))
        {
            Refresh([keep]);
            Say(Format("Editor.Simplify.Done", before - _edit.Actions.Count, _edit.Actions.Count));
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
        else { Say(Loc.Get("Editor.Stale")); }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private bool ConfirmDiscard() => _applied || (!Dirty && !_edit.CanUndo)
        || MessageWindow.Show(this, Loc.Get("Editor.Discard"), Loc.Get("Editor.Title"), MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(CancelEventArgs e)
    {
        EndCapture();
        EndPick();
        _pointing.Stop();
        (var cancel, _cancelPoint) = (_cancelPoint, null);
        cancel?.Invoke();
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
        Say(Loc.Get("Editor.Listening"));
    }

    private void EndCapture()
    {
        _control = null;
        if (!_capture.IsEnabled) { return; }
        _capture.Stop();
        ComponentDispatcher.ThreadFilterMessage -= CaptureMessage;
        CaptureChanged?.Invoke(false);
        UpdateState();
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
