using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Mapping;

/// <summary>Finds the windows of a macro when playback starts and turns positions inside them into screen pixels for every action.
/// The rule behind everything here: when the window is not what the macro expects, playback ends with a message and nothing is clicked.
/// Positions never scale and never fall back to the screen. While a button is held the corner of the window stands still, as it did while
/// recording: dragging a window by its title bar works and does not chase itself.</summary>
public sealed class WindowMapper
{
    public const string MissingKey = "State.WindowMissing";
    public const string AmbiguousKey = "State.WindowAmbiguous";
    public const string OtherKey = "State.WindowOther";
    public const string ClosedKey = "State.WindowClosed";
    public const string MinimisedKey = "State.WindowMinimised";
    public const string ScaledKey = "State.WindowScaled";
    public const string TooSmallKey = "State.WindowTooSmall";
    public const string OffScreenKey = "State.WindowOffScreen";
    public const string CoveredKey = "State.WindowCovered";
    public const string OutsideKey = "State.WindowOutside";
    public const string NotInFrontKey = "State.WindowNotInFront";

    private readonly IWindowSource _source;
    private readonly List<(WindowRef Window, nint Handle)> _windows;
    private readonly HashSet<MouseButton> _held = [];
    private (WindowRef Window, nint Handle) _last;
    private readonly Dictionary<nint, PixelPoint> _frozen = [];

    private WindowMapper(IWindowSource source, List<(WindowRef, nint)> windows)
    {
        _source = source;
        _windows = windows;
        _last = windows[0];
    }

    /// <summary>The window of the first position in the macro: it comes to the front when playback starts.</summary>
    public nint First => _windows[0].Handle;

    public static MouseTarget? TargetOf(MacroAction action) => action switch
    {
        MouseMoveAction m => m.Target,
        MouseButtonAction b => b.Target,
        _ => null,
    };

    /// <summary>The different windows of a macro, in the order of their first use (sizes ignored).</summary>
    public static IReadOnlyList<WindowRef> WindowsOf(IEnumerable<MacroAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var found = new List<WindowRef>();
        WindowRef? last = null;
        foreach (var a in actions)
        {
            if (TargetOf(a)?.InWindow?.Window is { } w && !ReferenceEquals(w, last))
            {
                last = w;
                if (!found.Any(w.SameWindow))
                {
                    found.Add(w);
                }
            }
        }

        return found;
    }

    /// <summary>Window coordinates without a window (never written by a release): they cannot be played and are not guessed.</summary>
    public static bool HasUnknownWindow(IEnumerable<MacroAction> actions) =>
        actions.Any(a => TargetOf(a) is { InWindow: null, Space: not CoordSpace.Screen });

    /// <summary>Finds every window of the macro. A window <paramref name="chosen"/> by the user stands for one of the same program and kind,
    /// also with another title; without it the title must match exactly, so a macro never clicks in another document or page by accident.</summary>
    public static (WindowMapper? Mapper, string? ProblemKey, string? Window) Find(IReadOnlyList<WindowRef> windows, nint chosen, IWindowSource source)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(source);
        var chosenId = chosen == 0 ? null : source.Identify(chosen);
        if (chosen != 0 && (chosenId is null || !windows.Any(w => w.SameProgram(chosenId.ClassName, chosenId.Process))))
        {
            return (null, OtherKey, windows[0].ShortName);
        }

        var all = source.Visible();
        var result = new List<(WindowRef, nint)>();
        foreach (var w in windows)
        {
            if (chosenId is not null && w.SameProgram(chosenId.ClassName, chosenId.Process) && !result.Any(r => r.Item2 == chosen))
            {
                result.Add((w, chosen));
                continue;
            }

            var same = all.Where(c => c.Title == w.Title && w.SameProgram(c.ClassName, c.Process)).ToList();
            if (same.Count != 1)
            {
                return (null, same.Count == 0 ? MissingKey : AmbiguousKey, w.ShortName);
            }

            result.Add((w, same[0].Handle));
        }

        return (new WindowMapper(source, result), null, null);
    }

    /// <summary>The screen pixel of a move or button inside a window; throws <see cref="PlaybackProblemException"/> when the window does not fit.</summary>
    public PixelPoint Map(MacroAction action, MonitorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var at = TargetOf(action)?.InWindow ?? throw new ArgumentException("The action has no window position.", nameof(action));
        _last = _windows.First(w => w.Window.SameWindow(at.Window));
        var handle = _last.Handle;
        if (_source.View(handle) is not { } view)
        {
            throw Problem(ClosedKey, at);
        }

        if (view.Minimised)
        {
            throw Problem(MinimisedKey, at);
        }

        var button = action as MouseButtonAction;
        if (button is { Down: true } && (_held.Count == 0 || _held.Contains(button.Button)))
        {
            _held.Clear(); // a new press (also after a macro that never released the last one) looks at the window again
            _frozen.Clear();
        }

        if (_held.Count > 0 && _frozen.TryGetValue(handle, out var corner))
        {
            view = view with { Origin = corner };
        }

        var press = button is { Down: true };
        var point = new PixelPoint(view.Origin.X + at.X, view.Origin.Y + at.Y);
        if (press)
        {
            Check(at, view, point, handle, layout);
        }

        switch (button)
        {
            case { Down: true }:
                _held.Add(button.Button);
                _frozen[handle] = view.Origin;
                break;
            case { Down: false }:
                _held.Remove(button.Button);
                break;
        }

        return point;
    }

    private void Check(WindowPoint at, WindowView view, PixelPoint point, nint handle, MonitorLayout layout)
    {
        var resized = view.Width != at.Window.Width || view.Height != at.Window.Height;
        if (resized && DpiAt(view, layout) != at.Window.Dpi)
        {
            throw Problem(ScaledKey, at); // another scale moved the content; the same size in pixels (most games) did not
        }

        var inside = at.X >= 0 && at.Y >= 0 && at.X < view.Width && at.Y < view.Height;
        if (at.Inside && !inside)
        {
            throw Problem(TooSmallKey, at);
        }

        if (!layout.Monitors.Any(m => m.Bounds.Contains(point.X, point.Y)))
        {
            throw Problem(OffScreenKey, at);
        }

        // Also for the title bar, the menu and places outside the window: whatever is there now may be another program.
        if (!_source.Reaches(handle, point))
        {
            throw Problem(inside ? CoveredKey : OutsideKey, at);
        }
    }

    /// <summary>Keys, text and the wheel have no position, but in a macro of a window they belong to that window as well: they are sent only
    /// while one of its windows is in front (the wheel: under the cursor). Releases always pass, so nothing stays held.</summary>
    public void CheckInput(MacroAction action)
    {
        if (action is not (KeyAction { Down: true } or TypeTextAction or WheelAction))
        {
            return;
        }

        var wheel = action is WheelAction;
        foreach (var (_, handle) in _windows)
        {
            if (_source.View(handle) is { Minimised: false } && (wheel ? _source.ReachesCursor(handle) : _source.InFront(handle)))
            {
                return;
            }
        }

        var view = _source.View(_last.Handle);
        throw new PlaybackProblemException(view is null ? ClosedKey : view.Minimised ? MinimisedKey : wheel ? CoveredKey : NotInFrontKey, _last.Window.ShortName);
    }

    /// <summary>The scale of the monitor with the middle of the window (Windows uses the one with its larger part).</summary>
    public static int DpiAt(WindowView view, MonitorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(layout);
        var x = view.Origin.X + (view.Width / 2);
        var y = view.Origin.Y + (view.Height / 2);
        return (layout.Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y)) ?? layout.Primary).Dpi;
    }

    private static PlaybackProblemException Problem(string key, WindowPoint at) => new(key, at.Window.ShortName);
}
