using System.Collections.Immutable;
using ReTasked.Core.Format;

namespace ReTasked.Core.Model;

/// <summary>History shares unchanged actions and delays. Absolute offsets are materialized only for display and export.</summary>
public sealed class MacroEditor
{
    public readonly record struct Row(int Index, bool Paired);
    private readonly record struct Step(MacroAction Action, long Delay);
    private readonly Macro source;
    private ImmutableList<Step> _steps;
    private readonly Stack<ImmutableList<Step>> _undo = new();
    private readonly Stack<ImmutableList<Step>> _redo = new();
    private List<MacroAction>? _timeline;
    private List<Row>? _rows;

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

    private List<MacroAction> Timeline()
    {
        var result = new List<MacroAction>(_steps.Count);
        long time = 0;
        foreach (var (a, delay) in _steps)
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
        for (int i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            bool pair = held.Count == 0 && buttons.Count == 0 && i + 1 < actions.Count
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
    }

    private bool Commit(ImmutableList<Step> steps)
    {
        if (ReadOnly) { return false; }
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

    public bool Insert(int index, MacroAction action, long delay)
    {
        if (ReadOnly || action is UnknownAction || (action is MouseMoveAction && GameMode)
            || (action is MouseDeltaAction && !GameMode && Actions.Any(a => a is MouseMoveAction or MouseButtonAction)))
        {
            return false;
        }
        return Commit(_steps.Insert(index, new Step(action, delay)));
    }

    private Step Replace(int index, MacroAction action, long delay)
        => new(action.AtTime(0, _steps[index].Action.Extra), delay);

    public bool Change(int index, MacroAction action, long delay)
        => !ReadOnly && action.GetType() == _steps[index].Action.GetType()
            && Commit(_steps.SetItem(index, Replace(index, action, delay)));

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
        return release is not null && Commit(_steps.SetItem(i, Replace(i, action, delay))
            .SetItem(i + 1, Replace(i + 1, release, hold)));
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

    private bool Remove(HashSet<int> indices)
    {
        if (ReadOnly) { throw new InvalidOperationException("Unknown actions cannot be retimed."); }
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
