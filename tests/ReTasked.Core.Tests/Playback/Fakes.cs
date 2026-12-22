using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Tests.Playback;

internal sealed class FakeClock : IClock
{
    public long Now { get; set; } = 1_000_000;

    public long Frequency => 10_000_000;

    public long Ms(long ms) => ms * Frequency / 1000;
}

/// <summary>Jumps the clock to the due time; <see cref="StallAt"/> adds extra lateness on one call; <see cref="OnWait"/> runs before each wait.</summary>
internal sealed class FakeWaiter(FakeClock clock, StopFlag stop) : IWaiter
{
    public int Calls { get; private set; }

    public int StallAt { get; init; } = -1;

    public long StallTicks { get; init; }

    public Action<int>? OnWait { get; set; }

    public bool WaitUntil(long dueTicks)
    {
        OnWait?.Invoke(Calls);
        if (Calls == StallAt)
        {
            clock.Now = Math.Max(clock.Now, dueTicks) + StallTicks;
        }
        else
        {
            clock.Now = Math.Max(clock.Now, dueTicks);
        }

        Calls++;
        return !stop.IsSet;
    }
}

/// <summary>A sink that keeps the logical held set of everything it received, like the OS would.</summary>
internal sealed class TrackingSink : IInputSink
{
    public List<InputEvent> Events { get; } = [];

    public List<int> CallSizes { get; } = [];

    public HashSet<(int Vk, int Scan, bool Ext)> HeldKeys { get; } = [];

    public HashSet<MouseButton> HeldButtons { get; } = [];

    /// <summary>Throw on the n-th accepted event (0-based); -1 = never.</summary>
    public int ThrowAt { get; set; } = -1;

    /// <summary>Accept only this many events in total, then block one call (UIPI); -1 = no limit.</summary>
    public int AcceptLimit { get; set; } = -1;

    /// <summary>Raise the stop flag when this many events were received.</summary>
    public int StopAt { get; set; } = -1;

    public StopFlag? Stop { get; set; }

    public bool NothingHeld => HeldKeys.Count == 0 && HeldButtons.Count == 0;

    public int Send(ReadOnlySpan<InputEvent> events)
    {
        CallSizes.Add(events.Length);
        var accepted = 0;
        foreach (var e in events)
        {
            if (ThrowAt >= 0 && Events.Count == ThrowAt)
            {
                ThrowAt = -1;
                throw new InvalidOperationException("sink failure");
            }

            if (AcceptLimit >= 0 && Events.Count >= AcceptLimit)
            {
                AcceptLimit = -1; // one block, like a window with higher privileges that then loses the foreground
                break;
            }

            Events.Add(e);
            accepted++;
            Apply(e);
            if (Events.Count == StopAt)
            {
                Stop?.Request(StopMode.Immediately, "test");
            }
        }

        return accepted;
    }

    private void Apply(InputEvent e)
    {
        if (e.Kind is InputKind.Key or InputKind.Unicode)
        {
            if (e.Down)
            {
                HeldKeys.Add((e.Vk, e.Scan, e.Extended));
            }
            else
            {
                HeldKeys.Remove((e.Vk, e.Scan, e.Extended));
            }
        }
        else if (e.Kind == InputKind.Button)
        {
            if (e.Down)
            {
                HeldButtons.Add(e.Button);
            }
            else
            {
                HeldButtons.Remove(e.Button);
            }
        }
    }
}

internal sealed class FakePhysical(params int[] down) : IPhysicalKeyState
{
    public bool IsPhysicallyDown(int vk) => down.Contains(vk);
}

internal sealed class FakeKeepAwake : IKeepAwake
{
    public int Acquired { get; private set; }

    public int Released { get; private set; }

    public bool Held => Acquired > Released;

    public void Acquire() => Acquired++;

    public void Release() => Released++;
}

internal sealed class Rig
{
    public Rig(int stallAt = -1, long stallMs = 0, int[]? physicallyDown = null)
    {
        Waiter = new FakeWaiter(Clock, Stop) { StallAt = stallAt, StallTicks = Clock.Ms(stallMs) };
        Physical = new FakePhysical(physicallyDown ?? []);
        Sink.Stop = Stop;
        Engine = new PlaybackEngine(Clock, Waiter, Sink, Stop, Held, Physical, KeepAwake);
        Engine.Sent = t => SendTimes.Add(t);
    }

    public FakeClock Clock { get; } = new();

    public StopFlag Stop { get; } = new();

    public TrackingSink Sink { get; } = new();

    public HeldInputSet Held { get; } = new();

    public FakePhysical Physical { get; }

    public FakeKeepAwake KeepAwake { get; } = new();

    public FakeWaiter Waiter { get; }

    public PlaybackEngine Engine { get; }

    public List<long> SendTimes { get; } = [];

    public static ActionTranslator Desktop => new(_ => (100, 200), gameMode: false);

    public PlaybackResult Run(IReadOnlyList<MacroAction> actions, PlaybackOptions? options = null) =>
        Engine.Run(actions, new ActionTranslator(_ => (100, 200), ActionTranslator.IsGameMode(actions)), options ?? new PlaybackOptions());
}
