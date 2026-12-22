using System.Collections.Immutable;
using ReTasked.Core.Format;

namespace ReTasked.Core.Model;

/// <summary>History shares unchanged actions and delays. Absolute offsets are materialized only for display and export.</summary>
public sealed class MacroEditor
{
    public readonly record struct Row(int Index, bool Paired);

    /// <summary>What the editor shows as one step: rows <paramref name="Row"/> to Row + Count - 1; more than one only for a mouse movement.</summary>
    public readonly record struct ViewStep(int Row, int Count);

    /// <summary>Apart is for this session only and never saved: a press that is not joined with the release after it, or a move that does not join its neighbours.</summary>
    private readonly record struct Step(MacroAction Action, long Delay, bool Apart = false);
    private readonly Macro source;
    private ImmutableList<Step> _steps;
    private readonly Stack<ImmutableList<Step>> _undo = new();
    private readonly Stack<ImmutableList<Step>> _redo = new();
    private List<MacroAction>? _timeline;
    private List<Row>? _rows;
    private List<ViewStep>? _view;

    public MacroEditor(Macro source)
    {
        this.source = source;
        ReadOnly = source.Actions.Any(a => a is UnknownAction);
        long previous = 0;
        var steps = ImmutableList.CreateBuilder<Step>();
        foreach (var a in source.Actions)
        {
            steps.Add(new Step(a, a.TimeUs - previous));
            previous = a.TimeUs;
        }
        _steps = steps.ToImmutable();
    }

    /// <summary>True when a key or mouse button pressed before <paramref name="index"/> is still down there (a wait would hold it).</summary>
    public bool InsideHeldInput(int index)
    {
        var keys = new HashSet<(int Vk, int Scan, bool Extended)>();
        var buttons = new HashSet<MouseButton>();
        var actions = Actions;
        for (var i = 0; i < Math.Min(index, actions.Count); i++)
        {
            switch (actions[i])
            {
                case KeyAction k when k.Down:
                    keys.Add((k.Vk, k.ScanCode, k.Extended));
                    break;
                case KeyAction k:
                    keys.Remove((k.Vk, k.ScanCode, k.Extended));
                    break;
                case MouseButtonAction b when b.Down:
                    buttons.Add(b.Button);
                    break;
                case MouseButtonAction b:
                    buttons.Remove(b.Button);
                    break;
            }
        }

        return keys.Count > 0 || buttons.Count > 0;
    }

    public bool CanUndo => _undo.Count != 0;
    public bool CanRedo => _redo.Count != 0;
    public bool Undo() => Restore(_undo, _redo);
    public bool Redo() => Restore(_redo, _undo);
    public bool ReadOnly { get; }
    public bool GameMode => Playback.ActionTranslator.IsGameMode(Actions);
    public long Delay(int index) => _steps[index].Delay;
    public IReadOnlyList<Row> Rows => _rows ??= Group();
    public IReadOnlyList<MacroAction> Actions => _timeline ??= Timeline();

    /// <summary>The rows with neighbouring mouse moves joined. Only a view: the actions stay as they are.</summary>
    public IReadOnlyList<ViewStep> View => _view ??= Join();

    /// <summary>The same object as long as nobody edits this action, also when other actions are added, deleted or retimed.</summary>
    public MacroAction Identity(int index) => _steps[index].Action;

    /// <summary>How long a key or button that was added by hand stays down.</summary>
    public const long DefaultHoldUs = 80_000;

    private List<MacroAction> Timeline()
    {
        var result = new List<MacroAction>(_steps.Count);
        long time = 0;
        foreach (var (a, delay, _) in _steps)
        {
            time += delay;
            result.Add(a.TimeUs == time ? a : a.AtTime(time, a.Extra));
        }
        return result;
    }

    private List<Row> Group()
    {
        var actions = Actions;
        var result = new List<Row>(actions.Count);
        var held = new HashSet<(int Vk, int Scan, bool Extended)>();
        var buttons = new HashSet<MouseButton>();
        var apart = _steps.Select(s => s.Apart).ToArray();
        for (int i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            bool pair = !apart[i] && held.Count == 0 && buttons.Count == 0 && i + 1 < actions.Count
                && (a, actions[i + 1]) switch
                {
                    (KeyAction { Down: true } k, KeyAction { Down: false } u) =>
                        k.Vk == u.Vk && k.ScanCode == u.ScanCode && k.Extended == u.Extended,
                    (MouseButtonAction { Down: true } b, MouseButtonAction { Down: false } u) =>
                        b.Button == u.Button && b.Target == u.Target,
                    _ => false,
                };
            result.Add(new Row(i, pair));
            if (pair) { i++; }
            else if (a is KeyAction key)
            {
                var id = (key.Vk, key.ScanCode, key.Extended);
                if (key.Down) { held.Add(id); } else { held.Remove(id); }
            }
            else if (a is MouseButtonAction button)
            {
                if (button.Down) { buttons.Add(button.Button); } else { buttons.Remove(button.Button); }
            }
        }
        return result;
    }

    private List<ViewStep> Join()
    {
        var steps = _steps.ToArray();
        var result = new List<ViewStep>();
        for (var r = 0; r < Rows.Count;)
        {
            var i = Rows[r].Index;
            var count = 1;
            while (r + count < Rows.Count && Joins(steps[i + count - 1], steps[i + count])) { count++; }
            result.Add(new ViewStep(r, count));
            r += count;
        }
        return result;
    }

    /// <summary>One movement: no rest on the way and the same kind of place. A move is never a pair, so rows and actions run in step here.</summary>
    private static bool Joins(Step a, Step b) => !a.Apart && !b.Apart && b.Delay < RestUs && (a.Action, b.Action) switch
    {
        (MouseMoveAction m, MouseMoveAction n) => m.Target.Space == n.Target.Space && SameWindow(m.Target.InWindow?.Window, n.Target.InWindow?.Window),
        (MouseDeltaAction, MouseDeltaAction) => true,
        _ => false,
    };

    /// <summary>A window that was resized on the way is still the same place.</summary>
    private static bool SameWindow(WindowRef? a, WindowRef? b) => a is null || b is null ? a is null && b is null : a.SameWindow(b);

    private bool Restore(Stack<ImmutableList<Step>> from, Stack<ImmutableList<Step>> to)
    {
        if (!from.TryPop(out var previous)) { return false; }
        to.Push(_steps);
        Reset(previous);
        return true;
    }

    private void Reset(ImmutableList<Step> steps)
    {
        _steps = steps;
        _timeline = null;
        _rows = null;
        _view = null;
    }

    /// <summary>One undo step. Whatever was edited, no key or button is left down at the end.</summary>
    private bool Commit(ImmutableList<Step> steps, bool release = true)
    {
        if (ReadOnly) { return false; }
        if (release && steps != _steps) { steps = Release(steps); }
        long remaining = ActionCodec.MaxTimeUs;
        foreach (var step in steps)
        {
            if (step.Delay < 0 || step.Delay > remaining) { return false; }
            remaining -= step.Delay;
        }
        if (steps == _steps) { return true; }
        _undo.Push(_steps);
        _redo.Clear();
        Reset(steps);
        return true;
    }

    /// <summary>Adds a key or a mouse button as a press with its release, so that nothing stays down.</summary>
    public bool InsertPress(int index, MacroAction press, long delay, long hold = DefaultHoldUs)
        => !ReadOnly && IsDown(press) && Flip(press, false) is { } release && Commit(_steps.InsertRange(index, [new Step(press, delay), new Step(release, hold)]));

    /// <summary>Adds one action as it is. A press added this way has no release yet: see <see cref="InsertPress"/>.</summary>
    /// <param name="apart">True: a mouse move that is shown as a step of its own and not as a part of the movement next to it.</param>
    public bool Insert(int index, MacroAction action, long delay, bool apart = false)
    {
        if (ReadOnly || action is UnknownAction || (action is MouseMoveAction && GameMode)
            || (action is MouseDeltaAction && !GameMode && Actions.Any(a => a is MouseMoveAction or MouseButtonAction)))
        {
            return false;
        }
        return Commit(_steps.Insert(index, new Step(action, delay, apart)), !IsDown(action));
    }

    private Step Replace(int index, MacroAction action, long delay)
        => _steps[index] with { Action = action.AtTime(0, _steps[index].Action.Extra), Delay = delay };

    /// <summary>Another key or button on a press or release is set on its partner too.</summary>
    public bool Change(int index, MacroAction action, long delay)
    {
        if (ReadOnly || action.GetType() != _steps[index].Action.GetType()) { return false; }
        var steps = _steps.ToBuilder();
        if (Same(Input(action), Input(_steps[index].Action)) == false)
        {
            foreach (var i in Partners(index))
            {
                steps[i] = steps[i] with { Action = WithInput(steps[i].Action, action) };
            }
        }
        steps[index] = Replace(index, action, delay);
        return Commit(steps.ToImmutable());
    }

    private static bool? Same(object? a, object? b) => a is null || b is null ? null : a.Equals(b);

    /// <summary>The key or mouse button that an action presses or releases.</summary>
    private static object? Input(MacroAction a) => a switch
    {
        KeyAction k => (k.Vk, k.ScanCode, k.Extended),
        MouseButtonAction b => b.Button,
        _ => null,
    };

    private static bool IsDown(MacroAction a) => a is KeyAction { Down: true } or MouseButtonAction { Down: true };

    private static MacroAction? Flip(MacroAction a, bool down) => a switch
    {
        KeyAction k => new KeyAction(0, k.Vk, k.ScanCode, k.Extended, down) { Extra = k.Extra },
        MouseButtonAction b => new MouseButtonAction(0, b.Button, down, b.Target) { Extra = b.Extra },
        _ => null,
    };

    private static MacroAction WithInput(MacroAction a, MacroAction input) => (a, input) switch
    {
        (KeyAction k, KeyAction n) => new KeyAction(0, n.Vk, n.ScanCode, n.Extended, k.Down) { Extra = k.Extra },
        (MouseButtonAction b, MouseButtonAction n) => new MouseButtonAction(0, n.Button, b.Down, b.Target) { Extra = b.Extra },
        _ => a,
    };

    /// <summary>The presses of one key or button up to its release, and that release: the hold the action at <paramref name="index"/> belongs to.</summary>
    private List<int> Partners(int index)
    {
        var input = Input(_steps[index].Action);
        var hold = new List<int>();
        var i = -1;
        foreach (var step in _steps)
        {
            i++;
            if (input is null || !input.Equals(Input(step.Action))) { continue; }
            hold.Add(i);
            if (IsDown(step.Action)) { continue; }
            if (hold.Contains(index)) { return hold; }
            hold.Clear();
        }
        return hold.Contains(index) ? hold : [];
    }

    /// <summary>Adds the missing releases at the end, the last press first.</summary>
    private static ImmutableList<Step> Release(ImmutableList<Step> steps)
    {
        var held = new Dictionary<object, (int At, MacroAction Press)>();
        var i = 0;
        foreach (var step in steps)
        {
            if (Input(step.Action) is { } input)
            {
                if (IsDown(step.Action)) { held[input] = (i, step.Action); } else { held.Remove(input); }
            }
            i++;
        }
        foreach (var (at, press) in held.Values.OrderByDescending(h => h.At))
        {
            steps = steps.Add(new Step(Flip(press, false)!.AtTime(0, null), at == steps.Count - 1 ? DefaultHoldUs : 0));
        }
        return steps;
    }

    public enum PressKind { Tap, Down, Up }

    /// <summary>What a key or mouse button row does; null for every other row.</summary>
    public PressKind? Press(int row)
    {
        var (i, paired) = Rows[row];
        var a = Actions[i];
        return Input(a) is null ? null : paired ? PressKind.Tap : IsDown(a) ? PressKind.Down : PressKind.Up;
    }

    /// <summary>A press and its release make one row only when nothing else is held around them.</summary>
    public bool CanTap(int row)
    {
        var (i, _) = Rows[row];
        return Press(row) switch
        {
            null => false,
            _ when ReadOnly => false,
            PressKind.Tap => true,
            PressKind.Up when Before(i) => !InsideHeldInput(i - 1),
            _ => !InsideHeldInput(i),
        };
    }

    /// <summary>The press directly before the release at <paramref name="i"/>.</summary>
    private bool Before(int i) => i > 0 && IsDown(_steps[i - 1].Action) && Input(_steps[i - 1].Action)!.Equals(Input(_steps[i].Action));

    /// <summary>Turns a row into "press and release", "press and hold" or "release".</summary>
    public bool SetPress(int row, PressKind kind)
    {
        if (ReadOnly || Press(row) is not { } now || (kind == PressKind.Tap && !CanTap(row))) { return false; }
        if (now == kind) { return true; }
        var i = Rows[row].Index;
        var steps = _steps.ToBuilder();
        var step = steps[i];
        switch (now, kind)
        {
            case (PressKind.Tap, PressKind.Down):
                steps[i] = step with { Apart = true };
                break;
            case (PressKind.Tap, _):
                steps.RemoveAt(i);
                steps[i] = steps[i] with { Delay = step.Delay };
                break;
            case (PressKind.Down, PressKind.Up):
            case (PressKind.Up, PressKind.Down):
                steps[i] = step with { Action = Flip(step.Action, kind == PressKind.Down)!, Apart = true };
                if (kind == PressKind.Up)
                {
                    foreach (var p in Partners(i).Where(p => p > i).Reverse()) { Drop(steps, p); }
                }
                if (kind == PressKind.Down) { steps.Insert(i + 1, new Step(Flip(step.Action, false)!.AtTime(0, null), DefaultHoldUs)); }
                break;
            case (PressKind.Down, _):
                Join(steps, Partners(i));
                break;
            default:
                if (Before(i)) { Join(steps, [i - 1, i]); break; }
                steps.Insert(i, new Step(Flip(step.Action, true)!.AtTime(0, null), step.Delay));
                steps[i + 1] = step with { Delay = DefaultHoldUs };
                break;
        }
        return Commit(steps.ToImmutable());
    }

    /// <summary>Makes one press and release out of a whole hold (repeated presses and the release, if there is one). What else ran during the
    /// hold comes after it and keeps its time.</summary>
    private static void Join(ImmutableList<Step>.Builder steps, List<int> hold)
    {
        var press = hold[0];
        var release = hold[^1];
        var extra = release > press && !IsDown(steps[release].Action) ? steps[release].Action.Extra : null;
        var time = DefaultHoldUs;
        if (release > press && release - press == hold.Count - 1)
        {
            time = Enumerable.Range(press + 1, hold.Count - 1).Sum(i => steps[i].Delay);
            steps.RemoveRange(press + 1, hold.Count - 1);
        }
        else
        {
            for (var i = hold.Count - 1; i > 0; i--) { Drop(steps, hold[i]); }
        }
        steps[press] = steps[press] with { Apart = false };
        steps.Insert(press + 1, new Step(Flip(steps[press].Action, false)!.AtTime(0, extra), time));
    }

    /// <summary>Takes one action out; the ones after it keep their time.</summary>
    private static void Drop(ImmutableList<Step>.Builder steps, int index)
    {
        if (index + 1 < steps.Count) { steps[index + 1] = steps[index + 1] with { Delay = steps[index + 1].Delay + steps[index].Delay }; }
        steps.RemoveAt(index);
    }

    public bool EditRow(int row, MacroAction action, long delay, long hold)
    {
        var (i, paired) = Rows[row];
        if (!paired) { return Change(i, action, delay); }
        if (action.GetType() != _steps[i].Action.GetType()) { return false; }
        MacroAction? release = action switch
        {
            KeyAction { Down: true } k => new KeyAction(0, k.Vk, k.ScanCode, k.Extended, false),
            MouseButtonAction { Down: true } b => new MouseButtonAction(0, b.Button, false, b.Target),
            _ => null,
        };
        if (release is null) { return false; }
        return Commit(_steps.SetItem(i, Replace(i, action, delay)).SetItem(i + 1, Replace(i + 1, release, hold)));
    }

    public bool SetDelays(IEnumerable<int> rows, long delay)
    {
        var steps = _steps.ToBuilder();
        foreach (var row in rows)
        {
            int i = Rows[row].Index;
            if (steps[i].Delay != delay) { steps[i] = steps[i] with { Delay = delay }; }
        }
        return Commit(steps.ToImmutable());
    }

    public bool DeleteRows(IEnumerable<int> rows)
    {
        var remove = new HashSet<int>();
        foreach (var row in rows)
        {
            var (i, paired) = Rows[row];
            remove.Add(i);
            if (paired) { remove.Add(i + 1); }
        }
        return Remove(remove);
    }

    /// <summary>The largest allowed deviation of a simplified path, in pixels.</summary>
    public const int MaxTolerance = 100;

    /// <summary>A pause this long after a move means that the cursor rests there on purpose (a tooltip, a menu that opens): the move stays.</summary>
    private const long RestUs = 100_000;

    /// <summary>Longer runs are simplified piece by piece, so that no path makes the work grow with the square of its length.</summary>
    private const int MaxRun = 1024;

    /// <summary>Game-mode movement is relative: leaving steps out would turn the camera differently.</summary>
    public bool CanSimplify => !ReadOnly && !GameMode;

    /// <summary>How many actions stay after <see cref="Simplify"/> with the same arguments.</summary>
    public int CountAfterSimplify(IReadOnlyCollection<int>? rows, int tolerance) => _steps.Count - Needless(rows, tolerance).Count;

    /// <summary>Removes the moves that change the path by no more than <paramref name="tolerance"/> pixels, in the given rows or everywhere.
    /// The other actions keep their times. One undo step.</summary>
    public bool Simplify(IReadOnlyCollection<int>? rows, int tolerance)
    {
        if (!CanSimplify || tolerance is < 0 or > MaxTolerance) { return false; }
        var remove = Needless(rows, tolerance);
        if (remove.Count == 0) { return true; }
        var steps = ImmutableList.CreateBuilder<Step>();
        long carried = 0;
        for (var i = 0; i < _steps.Count; i++)
        {
            var step = _steps[i];
            carried += step.Delay;
            if (remove.Contains(i)) { continue; }
            steps.Add(step with { Delay = carried });
            carried = 0;
        }
        return Commit(steps.ToImmutable());
    }

    private HashSet<int> Needless(IReadOnlyCollection<int>? rows, int tolerance)
    {
        var remove = new HashSet<int>();
        if (!CanSimplify || tolerance is < 0 or > MaxTolerance) { return remove; }
        var selected = rows is null ? null : rows.Select(r => Rows[r].Index).ToHashSet();
        var held = new HashSet<MouseButton>();
        var run = new List<(int Index, MouseTarget Target)>();
        var actions = Actions;
        for (var i = 0; i < actions.Count; i++)
        {
            if (actions[i] is MouseMoveAction m && held.Count == 0 && selected?.Contains(i) != false)
            {
                if (run.Count == MaxRun || (run.Count > 0 && (!SamePlace(run[^1].Target, m.Target) || actions[i].TimeUs - actions[i - 1].TimeUs >= RestUs)))
                {
                    Reduce(run, tolerance, remove);
                    run.Clear();
                }
                run.Add((i, m.Target));
                continue;
            }
            Reduce(run, tolerance, remove);
            run.Clear();
            if (actions[i] is MouseButtonAction b)
            {
                if (b.Down) { held.Add(b.Button); } else { held.Remove(b.Button); }
            }
        }
        Reduce(run, tolerance, remove);
        return remove;
    }

    private static bool SamePlace(MouseTarget a, MouseTarget b) =>
        a.Space == b.Space && a.InWindow?.Window == b.InWindow?.Window && a.Monitor == b.Monitor;

    /// <summary>Ramer-Douglas-Peucker with the distance to the segment (not to its endless line). Both ends of the run always stay.</summary>
    private static void Reduce(List<(int Index, MouseTarget Target)> run, int tolerance, HashSet<int> remove)
    {
        var points = run.Select(r => ((double)r.Target.X, (double)r.Target.Y)).ToArray(); // side by side in memory: this loop is the hot one
        var parts = new Stack<(int From, int To)>();
        parts.Push((0, run.Count - 1));
        while (parts.TryPop(out var part))
        {
            var far = -1;
            double largest = (double)tolerance * tolerance;
            if (part.To > part.From + 1)
            {
                var (ax, ay) = points[part.From];
                var (dx, dy) = (points[part.To].Item1 - ax, points[part.To].Item2 - ay);
                var length = (dx * dx) + (dy * dy);
                for (var i = part.From + 1; i < part.To; i++)
                {
                    var (px, py) = (points[i].Item1 - ax, points[i].Item2 - ay);
                    var t = length == 0 ? 0 : Math.Clamp(((px * dx) + (py * dy)) / length, 0, 1);
                    var (ex, ey) = (px - (t * dx), py - (t * dy));
                    var d = (ex * ex) + (ey * ey);
                    if (d > largest) { (far, largest) = (i, d); }
                }
            }
            if (far >= 0)
            {
                parts.Push((part.From, far));
                parts.Push((far, part.To));
                continue;
            }
            for (var i = part.From + 1; i < part.To; i++) { remove.Add(run[i].Index); }
        }
    }

    public bool Delete(int index) => Remove([index]);

    /// <summary>A release goes with its last press and the presses go with their release: no key or button is left down.</summary>
    private void AddPartners(HashSet<int> indices)
    {
        var holds = new Dictionary<object, List<int>>();
        var i = -1;
        foreach (var step in _steps)
        {
            i++;
            if (Input(step.Action) is not { } input) { continue; }
            if (!holds.TryGetValue(input, out var presses)) { holds[input] = presses = []; }
            if (IsDown(step.Action)) { presses.Add(i); continue; }
            if (indices.Contains(i)) { indices.UnionWith(presses); }
            else if (presses.Count > 0 && presses.TrueForAll(indices.Contains)) { indices.Add(i); }
            presses.Clear();
        }
    }

    private bool Remove(HashSet<int> indices)
    {
        if (ReadOnly) { throw new InvalidOperationException("Unknown actions cannot be retimed."); }
        if (indices.Count == 0) { return true; }
        AddPartners(indices);
        var steps = _steps.Where((_, i) => !indices.Contains(i)).ToImmutableList();
        if (GameMode && !steps.Any(s => s.Action is MouseDeltaAction) && steps.Any(s => s.Action is MouseButtonAction))
        {
            return false;
        }
        return Commit(steps);
    }

    public Macro Build()
    {
        var result = new Macro { Name = source.Name };
        result.Actions.AddRange(Actions);
        result.Capabilities.AddRange(source.Capabilities);
        foreach (var pair in source.Extra)
        {
            result.Extra.Add(pair.Key, pair.Value?.DeepClone());
        }

        foreach (var pair in source.Streams)
        {
            result.Streams.Add(pair.Key, pair.Value);
        }

        foreach (var pair in source.Images)
        {
            result.Images.Add(pair.Key, pair.Value);
        }

        return result;
    }
}
