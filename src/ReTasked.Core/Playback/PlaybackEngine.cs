using ReTasked.Core.Model;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Playback;

public sealed class PlaybackOptions
{
    public const long DefaultMaxDurationUs = 8L * 3600 * 1_000_000;

    public int SpeedPermille { get; init; } = 1000;

    /// <summary>Number of iterations; 0 = until stopped.</summary>
    public int Loops { get; init; } = 1;

    /// <summary>Time limit for the whole playback (default 8 h, on); 0 switches it off.</summary>
    public long MaxDurationUs { get; init; } = DefaultMaxDurationUs;

    /// <summary>Randomness of the timing: every action moves by up to this many microseconds either way. 0 = off (the default).</summary>
    public int JitterUs { get; init; }

    /// <summary>Source of the timing randomness (null = a new unseeded generator when <see cref="JitterUs"/> is on).</summary>
    public Random? JitterSource { get; init; }

    /// <summary>Virtual keys of the program's own hotkeys: never replayed, even from an imported recording.</summary>
    public IReadOnlySet<int> OwnHotkeyVks { get; init; } = new HashSet<int>();

    public static long NextJitterUs(Random rng, int maxUs)
    {
        ArgumentNullException.ThrowIfNull(rng);
        return maxUs <= 0 ? 0 : rng.NextInt64(-maxUs, maxUs + 1L);
    }
}

public enum PlaybackOutcome
{
    Completed,
    Stopped,

    /// <summary>The sink accepted fewer events than given (UIPI or another block).</summary>
    Blocked,
    LimitReached,
    Failed,
}

public sealed record PlaybackResult(PlaybackOutcome Outcome, int Iterations, int Stalls, string Reason, Exception? Error = null);

/// <summary>Why playback must wait (an elevated foreground window, the secure desktop...). Null = go on.</summary>
public interface IPauseSource
{
    string? PauseReason();
}

/// <summary>The playback loop. Deadlines come from <see cref="Scheduler"/>; every send goes through <see cref="HeldInputSet"/>;
/// the finally block is the single exit path that calls <see cref="HeldInputSet.ReleaseAll"/>.</summary>
public sealed class PlaybackEngine(
    IClock clock,
    IWaiter waiter,
    IInputSink sink,
    StopFlag stop,
    HeldInputSet held,
    IPhysicalKeyState physical,
    IKeepAwake? keepAwake = null)
{
    /// <summary>Re-check interval of a pause, in milliseconds.</summary>
    public const int PausePollMs = 50;

    /// <summary>Extra stop layer polled between events (the stop key through GetAsyncKeyState). True = stop now.</summary>
    public Func<bool>? StopKeyProbe { get; set; }

    public IPauseSource? Pauses { get; set; }

    public Action<string>? Paused { get; set; }

    public Action? Resumed { get; set; }

    /// <summary>Called with the send time of every action (tests and the timing histogram).</summary>
    public Action<long>? Sent { get; set; }

    public PlaybackResult Run(IReadOnlyList<MacroAction> actions, IActionTranslator translator, PlaybackOptions options)
    {
        var scheduler = new Scheduler(clock.Frequency, options.SpeedPermille);
        var iterations = 0;
        var rng = options.JitterUs > 0 ? options.JitterSource ?? new Random() : null;
        try
        {
            keepAwake?.Acquire();
            if (actions.Any(a => a is UnknownAction { Critical: true }))
            {
                return new PlaybackResult(PlaybackOutcome.Failed, 0, 0, "The macro needs a newer version of the program.");
            }

            var duration = Math.Max(actions.Count > 0 ? actions[^1].TimeUs : 0, 1000);
            scheduler.Start(clock.Now);
            var deadline = options.MaxDurationUs > 0
                ? (long)Int128.Min(long.MaxValue, scheduler.T0 + (Int128)options.MaxDurationUs * clock.Frequency / 1_000_000)
                : long.MaxValue;
            var pollTicks = Math.Max(1, clock.Frequency * PausePollMs / 1000);
            Span<InputEvent> buffer = stackalloc InputEvent[4];
            long iterationBase = 0;
            while (options.Loops == 0 || iterations < options.Loops)
            {
                for (var i = 0; i < actions.Count; i++)
                {
                    if (CheckStop())
                    {
                        return Result(PlaybackOutcome.Stopped);
                    }

                    var jitter = rng is null ? 0 : (long)((Int128)PlaybackOptions.NextJitterUs(rng, options.JitterUs) * clock.Frequency / 1_000_000);
                    var offset = iterationBase + actions[i].TimeUs;
                    var due = scheduler.Due(offset, jitter);
                    long now;
                    while (true)
                    {
                        var reason = Pauses?.PauseReason();
                        if (reason is null)
                        {
                            var wake = Math.Min(due, deadline);
                            if (Pauses is not null)
                            {
                                wake = Math.Min(wake, clock.Now + pollTicks);
                            }

                            if (!waiter.WaitUntil(wake) || CheckStop())
                            {
                                return Result(PlaybackOutcome.Stopped);
                            }

                            reason = Pauses?.PauseReason();
                        }

                        now = clock.Now;
                        if (now >= deadline)
                        {
                            return Result(PlaybackOutcome.LimitReached, "The time limit was reached.");
                        }

                        if (reason is not null)
                        {
                            if (!WaitWhilePaused(scheduler, reason, deadline, pollTicks))
                            {
                                return Result(PlaybackOutcome.Stopped);
                            }

                            if (clock.Now >= deadline)
                            {
                                return Result(PlaybackOutcome.LimitReached, "The time limit was reached.");
                            }

                            due = scheduler.Due(offset, jitter);
                            continue;
                        }

                        if (now >= due)
                        {
                            break;
                        }
                    }

                    scheduler.Observe(now, due);

                    var n = Filter(buffer[..translator.Translate(actions[i], buffer)], options.OwnHotkeyVks);
                    if (!held.Send(sink, buffer[..n], stop))
                    {
                        if (stop.IsSet)
                        {
                            return Result(PlaybackOutcome.Stopped); // the elevated helper refused the batch because its stop key was pressed
                        }

                        return Result(PlaybackOutcome.Blocked, "Windows blocked the input (a window with higher privileges?).");
                    }

                    Sent?.Invoke(now);
                }

                iterations++;
                iterationBase += duration;
                if (stop.FinishIterationRequested)
                {
                    return Result(PlaybackOutcome.Stopped);
                }
            }

            return Result(PlaybackOutcome.Completed);
        }
        catch (Exception ex)
        {
            return new PlaybackResult(PlaybackOutcome.Failed, iterations, scheduler.Stalls, ex.Message, ex);
        }
        finally
        {
            held.ReleaseAll(sink, physical);
            try
            {
                keepAwake?.Release();
            }
            catch (Exception)
            {
                // Releasing the keep-awake request must not hide the playback result.
            }
        }

        PlaybackResult Result(PlaybackOutcome outcome, string? reason = null) =>
            new(outcome, iterations, scheduler.Stalls, reason ?? stop.Reason);
    }

    private static int Filter(Span<InputEvent> events, IReadOnlySet<int> ownHotkeys)
    {
        if (ownHotkeys.Count == 0)
        {
            return events.Length;
        }

        var n = 0;
        foreach (var e in events)
        {
            if (e.Kind == InputKind.Key && ownHotkeys.Contains(e.Vk))
            {
                continue;
            }

            events[n++] = e;
        }

        return n;
    }

    private bool CheckStop()
    {
        if (!stop.IsSet && StopKeyProbe?.Invoke() == true)
        {
            stop.Request(StopMode.Immediately, "Stop key");
        }

        return stop.IsSet;
    }

    /// <summary>Pause: release what we hold, move t0 by the pause length, never press again what was held. False = stopped while paused.</summary>
    private bool WaitWhilePaused(Scheduler scheduler, string reason, long deadline, long pollTicks)
    {
        held.ReleaseAll(sink, physical);
        scheduler.Pause(clock.Now);
        Paused?.Invoke(reason);
        do
        {
            if (!waiter.WaitUntil(Math.Min(deadline, clock.Now + pollTicks)) || CheckStop())
            {
                return false;
            }

            if (clock.Now >= deadline)
            {
                return true;
            }
        }
        while (Pauses?.PauseReason() is not null);

        // Key releases made while the input desktop was away were not seen; a release Windows refused at the pause is retried now.
        physical.ForgetHeld();
        if (held.Count > 0)
        {
            held.ReleaseAll(sink, physical);
        }

        scheduler.Resume(clock.Now);
        Resumed?.Invoke();
        return true;
    }
}

public enum AfterFinishAction
{
    None,
    Shutdown,
    Sleep,
    Lock,
    SignOut,
}

/// <summary>The after-finish action runs only with the user's consent and only after a normal finish: never after an error, a stop or a limit.</summary>
public static class AfterFinishPolicy
{
    public static bool ShouldRun(AfterFinishAction action, bool consent, PlaybackOutcome outcome) =>
        action != AfterFinishAction.None && consent && outcome == PlaybackOutcome.Completed;
}
