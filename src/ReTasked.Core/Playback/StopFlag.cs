namespace ReTasked.Core.Playback;

/// <summary>How a stop request ends playback.</summary>
public enum StopMode
{
    /// <summary>Stop before the next injected event (every emergency stop).</summary>
    Immediately,

    /// <summary>Finish the current loop iteration, then stop.</summary>
    FinishIteration,
}

/// <summary>The one atomic stop flag, checked before every injection and inside the spin wait.
/// <see cref="Event"/> is signalled for an immediate stop so a timer wait wakes at once.</summary>
public sealed class StopFlag : IDisposable
{
    private int _state; // 0 = none, 1 = finish iteration, 2 = immediately

    public ManualResetEvent Event { get; } = new(false);

    public bool IsSet => Volatile.Read(ref _state) == 2;

    public bool FinishIterationRequested => Volatile.Read(ref _state) == 1;

    public string Reason { get; private set; } = string.Empty;

    /// <summary>Raises the flag. An immediate request always wins over a finish-iteration request.</summary>
    public void Request(StopMode mode, string reason)
    {
        var wanted = mode == StopMode.Immediately ? 2 : 1;
        int current;
        do
        {
            current = Volatile.Read(ref _state);
            if (current >= wanted)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _state, wanted, current) != current);

        Reason = reason;
        if (wanted == 2)
        {
            Event.Set();
        }
    }

    /// <summary>Clears the flag before a new playback.</summary>
    public void Reset()
    {
        Volatile.Write(ref _state, 0);
        Reason = string.Empty;
        Event.Reset();
    }

    public void Dispose() => Event.Dispose();
}
