using ReTasked.Core.Model;

namespace ReTasked.Core.Safety;

/// <summary>Where playback last put the cursor and whether a person moved the mouse since. The corner failsafe is for a person:
/// a macro that clicks in a corner (Start, a close button) must not stop itself, while any real movement re-enables the rule.
/// Thread-safe (written by the playback and input threads, read by the safety poller).</summary>
public sealed class PlaybackCursor
{
    private long _placed = long.MinValue;
    private int _humanMoved = 1;

    /// <summary>Playback sent an absolute move to this pixel.</summary>
    public void Placed(PixelPoint point)
    {
        Interlocked.Exchange(ref _placed, Pack(point.X, point.Y));
        Volatile.Write(ref _humanMoved, 0);
    }

    /// <summary>Real (not our own) mouse movement arrived from the hook or Raw Input.</summary>
    public void HumanMoved() => Volatile.Write(ref _humanMoved, 1);

    /// <summary>Playback ended or started: nothing is owned.</summary>
    public void Reset()
    {
        Interlocked.Exchange(ref _placed, long.MinValue);
        Volatile.Write(ref _humanMoved, 1);
    }

    /// <summary>True when the cursor stands where playback put it and nobody moved the mouse since.</summary>
    public bool Owns(int x, int y) => Volatile.Read(ref _humanMoved) == 0 && Interlocked.Read(ref _placed) == Pack(x, y);

    private static long Pack(int x, int y) => ((long)x << 32) | (uint)y;
}
