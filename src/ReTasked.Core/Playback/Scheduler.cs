namespace ReTasked.Core.Playback;

/// <summary>Absolute deadlines from the macro start: due = t0 + offset / speed + jitter, in 64-bit (128-bit intermediate) integers,
/// so nothing accumulates over hours. A stall longer than the threshold moves t0 (re-anchor) instead of bursting; pause moves t0 too.</summary>
public sealed class Scheduler
{
    private long _pausedAt = -1;

    public Scheduler(long frequency, int speedPermille = 1000, long stallThresholdTicks = -1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frequency, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(speedPermille, 1);
        Frequency = frequency;
        SpeedPermille = speedPermille;
        StallThresholdTicks = stallThresholdTicks >= 0 ? stallThresholdTicks : frequency * 50 / 1000;
    }

    public long Frequency { get; }

    /// <summary>Playback speed in thousandths (1000 = recorded speed, 2000 = twice as fast).</summary>
    public int SpeedPermille { get; }

    public long StallThresholdTicks { get; }

    public long T0 { get; private set; }

    /// <summary>Number of re-anchors so far.</summary>
    public int Stalls { get; private set; }

    public void Start(long now)
    {
        T0 = now;
        Stalls = 0;
        _pausedAt = -1;
    }

    /// <summary>The deadline in ticks for an action at <paramref name="offsetUs"/> microseconds from the macro start.</summary>
    public long Due(long offsetUs, long jitterTicks = 0) =>
        T0 + (long)((Int128)offsetUs * Frequency * 1000 / ((Int128)1_000_000 * SpeedPermille)) + jitterTicks;

    /// <summary>Called after the wait for <paramref name="due"/> returned at <paramref name="now"/>.
    /// When the lateness exceeds the threshold t0 moves by the lateness, so later events keep their spacing. Returns true on a re-anchor.</summary>
    public bool Observe(long now, long due)
    {
        var late = now - due;
        if (late <= StallThresholdTicks)
        {
            return false;
        }

        T0 += late;
        Stalls++;
        return true;
    }

    public void Pause(long now)
    {
        if (_pausedAt < 0)
        {
            _pausedAt = now;
        }
    }

    public void Resume(long now)
    {
        if (_pausedAt >= 0)
        {
            T0 += now - _pausedAt;
            _pausedAt = -1;
        }
    }
}
