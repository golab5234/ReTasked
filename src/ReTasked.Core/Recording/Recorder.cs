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

    public MouseRecordMode Mode { get; } = mode;

    public List<MacroAction> Actions { get; } = [];

    public void AddHook(in HookRecord r)
    {
        var t = TimeUs(r.Qpc);
        if (r.Kind == HookKind.Key)
        {
            // The LL hook reports right Shift (0x36) with the extended flag; it is not an E0 key and is replayed without it.
            var scan = r.Scan & 0xFF;
            Actions.Add(new KeyAction(t, r.Vk & 0xFF, scan, r.IsExtended && scan != RightShiftScan, r.IsKeyDown));
            return;
        }

        switch (r.Message)
        {
            case HookRecord.WmMouseMove when Mode == MouseRecordMode.Desktop:
                Actions.Add(new MouseMoveAction(t, Target(r)));
                break;
            case HookRecord.WmMouseWheel or HookRecord.WmMouseHWheel:
                Actions.Add(new WheelAction(t, (short)(r.MouseData >> 16), r.Message == HookRecord.WmMouseHWheel));
                break;
            default:
                if (Button(r.Message, r.MouseData) is { } b)
                {
                    FlushDeltas(r.Qpc);
                    Actions.Add(new MouseButtonAction(t, b.Button, b.Down, Target(r)));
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

        var (dx, dy) = absolute ? _absolute.Convert(x, y, virtualDesktop ? layout.VirtualDesktop : layout.Primary.Bounds) : (x, y);
        if (_deltas.Add(qpc, dx, dy) is { } step)
        {
            Actions.Add(step);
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
            Actions.Add(step);
        }
    }

    private MouseTarget Target(HookRecord r)
    {
        var monitor = layout.Monitors.FirstOrDefault(m => m.Bounds.Contains(r.X, r.Y)) ?? layout.Primary;
        return MouseTarget.FromScreen(r.X, r.Y, monitor);
    }

    private long TimeUs(long qpc) => Math.Max(0, (long)((Int128)(qpc - startQpc) * 1_000_000 / frequency));
}
