using ReTasked.Core.Mapping;
using ReTasked.Core.Model;

namespace ReTasked.Core.Recording;

public enum MouseRecordMode
{
    /// <summary>Absolute positions from the hook.</summary>
    Desktop,

    /// <summary>Raw deltas from Raw Input; the hook supplies keys and buttons only.</summary>
    Game,
}

/// <summary>Builds macro actions from filtered hook records (and raw deltas in Game mode). One authoritative source per mode:
/// Desktop = hook, Game = Raw Input. Runs on the consumer thread.</summary>
public sealed class Recorder(long frequency, long startQpc, MonitorLayout layout, MouseRecordMode mode)
{
    private const int RightShiftScan = 0x36;
    private readonly DeltaCoalescer _deltas = new(frequency, startQpc);
    private readonly AbsoluteToDelta _absolute = new();
    private long _lastUs;

    public MouseRecordMode Mode { get; } = mode;

    /// <summary>The monitors now; replaced when the display layout changes during the recording.</summary>
    public MonitorLayout Layout { get; set; } = layout;

    /// <summary>Set to store positions inside a window instead of screen positions.</summary>
    public WindowRecorder? Window { get; init; }

    public List<MacroAction> Actions { get; } = [];

    // Where the buttons of a window recording were on the screen, for ExcludeClick.
    private readonly Dictionary<MacroAction, PixelPoint> _onScreen = [];

    private readonly List<(long Time, PixelPoint Point)> _windowClicks = [];

    // The UI can receive the command before the privacy buffer releases the button events.
    public void ExcludeClick(long qpc, PixelPoint point) => _windowClicks.Add((TimeUs(qpc), point));

    private readonly List<(long Time, int[] Vks)> _chords = [];

    /// <summary>A shortcut with modifiers fired at <paramref name="qpc"/> while these modifier keys were held (also the record shortcut
    /// at the start and at the end): their press before it and their release after it are left out of the recording.</summary>
    public void ExcludeChord(long qpc, IReadOnlyCollection<int> modifierVks)
    {
        ArgumentNullException.ThrowIfNull(modifierVks);
        if (modifierVks.Count > 0)
        {
            _chords.Add((TimeUs(qpc), [.. modifierVks]));
        }
    }

    public IEnumerable<MacroAction> Snapshot()
    {
        if (_windowClicks.Count == 0 && _chords.Count == 0)
        {
            return Actions;
        }

        var omit = new HashSet<int>();
        OmitChordModifiers(omit);
        int next = 0, down = -1, up = -1;
        foreach (var (time, point) in _windowClicks)
        {
            while (next < Actions.Count && Actions[next].TimeUs <= time)
            {
                if (Actions[next] is MouseButtonAction { Button: MouseButton.Left } button)
                {
                    if (button.Down)
                    {
                        down = next;
                        up = -1;
                    }
                    else
                    {
                        up = next;
                    }
                }
                next++;
            }

            var last = up >= 0 ? up : down;
            if (last < 0 || Actions[last] is not MouseButtonAction click || time - click.TimeUs > 500000
                || Math.Abs((long)OnScreen(click).X - point.X) > 4 || Math.Abs((long)OnScreen(click).Y - point.Y) > 4)
            {
                continue;
            }
            if (down >= 0) { omit.Add(down); }
            if (up >= 0) { omit.Add(up); }
            else
            {
                // Activation can arrive before the corresponding release.
                for (int i = next; i < Actions.Count; i++)
                {
                    if (Actions[i] is not MouseButtonAction { Button: MouseButton.Left } edge) { continue; }
                    if (!edge.Down) { omit.Add(i); }
                    break;
                }
            }
        }
        return Actions.Where((_, i) => !omit.Contains(i));
    }

    private PixelPoint OnScreen(MouseButtonAction click) =>
        _onScreen.TryGetValue(click, out var p) ? p : new PixelPoint(click.Target.X, click.Target.Y);

    private void OmitChordModifiers(HashSet<int> omit)
    {
        foreach (var (time, vks) in _chords)
        {
            foreach (var vk in vks)
            {
                var down = -1;
                var after = Actions.Count;
                for (var i = 0; i < Actions.Count; i++)
                {
                    if (Actions[i] is not KeyAction k || k.Vk != vk)
                    {
                        continue;
                    }

                    if (k.TimeUs > time)
                    {
                        after = i;
                        break;
                    }

                    down = k.Down ? i : -1;
                }

                if (down >= 0)
                {
                    omit.Add(down);
                }

                for (var i = after; i < Actions.Count; i++)
                {
                    if (Actions[i] is KeyAction { Down: false } u && u.Vk == vk)
                    {
                        omit.Add(i);
                        break;
                    }

                    if (Actions[i] is KeyAction { Down: true } again && again.Vk == vk)
                    {
                        break;
                    }
                }
            }
        }
    }

    public void AddHook(in HookRecord r)
    {
        var t = TimeUs(r.Qpc);
        if (r.Kind == HookKind.Key)
        {
            // The LL hook reports right Shift (0x36) with the extended flag; it is not an E0 key and is replayed without it.
            var scan = r.Scan & 0xFF;
            Add(new KeyAction(t, r.Vk & 0xFF, scan, r.IsExtended && scan != RightShiftScan, r.IsKeyDown));
            return;
        }

        switch (r.Message)
        {
            case HookRecord.WmMouseMove when Mode == MouseRecordMode.Desktop:
                Add(new MouseMoveAction(t, Target(r, null, false)));
                break;
            case HookRecord.WmMouseWheel or HookRecord.WmMouseHWheel:
                Add(new WheelAction(t, (short)(r.MouseData >> 16), r.Message == HookRecord.WmMouseHWheel));
                break;
            default:
                if (Button(r.Message, r.MouseData) is { } b)
                {
                    FlushDeltas(r.Qpc);
                    Add(new MouseButtonAction(t, b.Button, b.Down, Target(r, b.Button, b.Down)));
                    if (Window is not null)
                    {
                        _onScreen[Actions[^1]] = new PixelPoint(r.X, r.Y);
                    }
                }

                break;
        }
    }

    /// <summary>One Raw Input mouse report (Game mode). <paramref name="absolute"/> = MOUSE_MOVE_ABSOLUTE, converted into deltas.</summary>
    public void AddRaw(long qpc, int x, int y, bool absolute, bool virtualDesktop)
    {
        if (Mode != MouseRecordMode.Game)
        {
            return;
        }

        var (dx, dy) = absolute ? _absolute.Convert(x, y, virtualDesktop ? Layout.VirtualDesktop : Layout.Primary.Bounds) : (x, y);
        if (_deltas.Add(qpc, dx, dy) is { } step)
        {
            Add(step);
        }
    }

    public void Finish(long qpc) => FlushDeltas(qpc);

    private static (MouseButton Button, bool Down)? Button(int message, int mouseData) => message switch
    {
        HookRecord.WmLButtonDown => (MouseButton.Left, true),
        HookRecord.WmLButtonUp => (MouseButton.Left, false),
        HookRecord.WmRButtonDown => (MouseButton.Right, true),
        HookRecord.WmRButtonUp => (MouseButton.Right, false),
        HookRecord.WmMButtonDown => (MouseButton.Middle, true),
        HookRecord.WmMButtonUp => (MouseButton.Middle, false),
        HookRecord.WmXButtonDown => ((mouseData >> 16) == 2 ? MouseButton.X2 : MouseButton.X1, true),
        HookRecord.WmXButtonUp => ((mouseData >> 16) == 2 ? MouseButton.X2 : MouseButton.X1, false),
        _ => null,
    };

    private void FlushDeltas(long qpc)
    {
        if (_deltas.Flush(qpc) is { } step)
        {
            Add(step);
        }
    }

    private MouseTarget Target(HookRecord r, MouseButton? button, bool down)
    {
        if (Window is { } window)
        {
            return window.Target(r.X, r.Y, button, down, Layout);
        }

        var current = Layout;
        var monitor = current.Monitors.FirstOrDefault(m => m.Bounds.Contains(r.X, r.Y)) ?? current.Primary;
        return MouseTarget.FromScreen(r.X, r.Y, monitor);
    }

    /// <summary>Hook and raw times come from two threads: an action is never stored before the previous one (the reader rejects that).</summary>
    private void Add(MacroAction action) => Actions.Add(action.TimeUs < _lastUs ? action.AtTime(_lastUs, null) : Track(action));

    private MacroAction Track(MacroAction action)
    {
        _lastUs = action.TimeUs;
        return action;
    }

    private long TimeUs(long qpc) => Math.Max(_lastUs, Math.Max(0, (long)((Int128)(qpc - startQpc) * 1_000_000 / frequency)));
}
