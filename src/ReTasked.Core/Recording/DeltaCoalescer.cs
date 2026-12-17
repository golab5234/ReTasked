using ReTasked.Core.Model;

namespace ReTasked.Core.Recording;

/// <summary>Game-mode path simplification at record time: raw deltas are merged into steps at least <see cref="StepTicks"/> apart
/// (1 ms by default) and the movement sum is kept exactly. An 8 kHz mouse becomes at most about 1000 steps per second.</summary>
public sealed class DeltaCoalescer(long frequency, long startQpc, long stepTicks = -1)
{
    private long _pendingDx;
    private long _pendingDy;
    private long _lastEmitQpc;
    private bool _emitted;

    public long StepTicks { get; } = stepTicks >= 0 ? stepTicks : frequency / 1000;

    /// <summary>Adds one raw report; returns a step when the previous step is at least <see cref="StepTicks"/> old.</summary>
    public MouseDeltaAction? Add(long qpc, int dx, int dy)
    {
        _pendingDx += dx;
        _pendingDy += dy;
        return !_emitted || qpc - _lastEmitQpc >= StepTicks ? Emit(qpc) : null;
    }

    /// <summary>The rest at the end of the recording (null when nothing is pending).</summary>
    public MouseDeltaAction? Flush(long qpc) => _pendingDx != 0 || _pendingDy != 0 ? Emit(qpc) : null;

    private MouseDeltaAction? Emit(long qpc)
    {
        if (_pendingDx == 0 && _pendingDy == 0)
        {
            return null;
        }

        // Steps larger than an int split is impossible in practice (a 1 ms window), clamp defensively and keep the rest pending.
        var dx = (int)Math.Clamp(_pendingDx, int.MinValue, int.MaxValue);
        var dy = (int)Math.Clamp(_pendingDy, int.MinValue, int.MaxValue);
        _pendingDx -= dx;
        _pendingDy -= dy;
        _lastEmitQpc = qpc;
        _emitted = true;
        return new MouseDeltaAction((long)((Int128)(qpc - startQpc) * 1_000_000 / frequency), dx, dy);
    }
}

/// <summary>Raw Input reports with MOUSE_MOVE_ABSOLUTE (tablets, remote desktop) are converted into deltas, never treated as deltas
/// and never dropped. Coordinates are 0-65535 over the virtual desktop (or the primary monitor without MOUSE_VIRTUAL_DESKTOP).</summary>
public sealed class AbsoluteToDelta
{
    private int _lastX = int.MinValue;
    private int _lastY;

    public (int Dx, int Dy) Convert(int ax, int ay, PixelRect space)
    {
        var x = (int)Math.Round((double)ax * (space.Width - 1) / 65535.0) + space.X;
        var y = (int)Math.Round((double)ay * (space.Height - 1) / 65535.0) + space.Y;
        if (_lastX == int.MinValue)
        {
            (_lastX, _lastY) = (x, y);
            return (0, 0);
        }

        var d = (x - _lastX, y - _lastY);
        (_lastX, _lastY) = (x, y);
        return d;
    }
}
