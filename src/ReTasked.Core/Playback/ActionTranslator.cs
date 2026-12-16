using ReTasked.Core.Model;

namespace ReTasked.Core.Playback;

/// <summary>Turns one macro action into sink events.</summary>
public interface IActionTranslator
{
    /// <summary>Writes the events for <paramref name="action"/> into <paramref name="output"/> (at least 2 long) and returns their count.</summary>
    int Translate(MacroAction action, Span<InputEvent> output);
}

/// <summary>Desktop mode: absolute moves to the mapped target. Game mode (the macro has raw deltas): relative moves only,
/// buttons press where the cursor is, absolute moves are never mixed in.</summary>
public sealed class ActionTranslator(Func<MouseTarget, (int Ax, int Ay)> toAbsolute, bool gameMode, RelativeCalibration? calibration = null) : IActionTranslator
{
    private readonly RelativeCalibration _calibration = calibration ?? new RelativeCalibration();

    public bool GameMode { get; } = gameMode;

    public static bool IsGameMode(IReadOnlyList<MacroAction> actions) => actions.Any(a => a is MouseDeltaAction);

    public int Translate(MacroAction action, Span<InputEvent> output)
    {
        switch (action)
        {
            case KeyAction k:
                output[0] = InputEvent.Key(k.Vk, k.ScanCode, k.Extended, k.Down);
                return 1;
            case MouseDeltaAction d:
                var (dx, dy) = _calibration.Apply(d.Dx, d.Dy);
                output[0] = InputEvent.MoveRelative(dx, dy);
                return 1;
            case MouseMoveAction m when !GameMode:
                var (ax, ay) = toAbsolute(m.Target);
                output[0] = InputEvent.MoveAbsolute(ax, ay);
                return 1;
            case MouseButtonAction b when GameMode:
                output[0] = InputEvent.MouseButton(b.Button, b.Down);
                return 1;
            case MouseButtonAction b:
                var (bx, by) = toAbsolute(b.Target);
                output[0] = InputEvent.MoveAbsolute(bx, by);
                output[1] = InputEvent.MouseButton(b.Button, b.Down);
                return 2;
            case WheelAction w:
                output[0] = InputEvent.Wheel(w.Delta, w.Horizontal);
                return 1;
            default:
                return 0;
        }
    }
}

/// <summary>Relative-move gain in thousandths with remainder carry, so the sum of a long path is kept exactly
/// (sum out = sum in x gain, rounded once, not per event). Gain = sent / received from a calibration pattern.</summary>
public sealed class RelativeCalibration
{
    private long _remX;
    private long _remY;

    public RelativeCalibration(int gainPermille = 1000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gainPermille, 1);
        GainPermille = gainPermille;
    }

    public int GainPermille { get; }

    /// <summary>The gain that compensates a system that turned <paramref name="sent"/> counts into <paramref name="received"/>.</summary>
    public static RelativeCalibration FromMeasurement(int sent, int received)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(received, 1);
        return new RelativeCalibration((int)Math.Max(1, ((long)sent * 1000 + received / 2) / received));
    }

    public (int Dx, int Dy) Apply(int dx, int dy)
    {
        if (GainPermille == 1000)
        {
            return (dx, dy);
        }

        return (Scale(dx, ref _remX), Scale(dy, ref _remY));
    }

    private int Scale(int d, ref long rem)
    {
        var total = (long)d * GainPermille + rem;
        var q = total / 1000;
        rem = total - (q * 1000);
        return (int)q;
    }
}
