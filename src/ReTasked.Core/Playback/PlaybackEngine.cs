using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Ports;
using ReTasked.Core.Safety;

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

    /// <summary>Shortcuts with modifiers: a key press that would complete one of them with the modifiers the playback holds is not replayed.</summary>
    public IReadOnlySet<Hotkey> OwnChords { get; init; } = new HashSet<Hotkey>();

    /// <summary>Wait until the user lets go of Ctrl, Shift, Alt and Win before the first action (they still hold the play shortcut).</summary>
    public bool WaitForModifierRelease { get; init; }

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

/// <param name="MessageKey">A localisation key that explains the end better than the outcome (a pixel wait that timed out...).</param>
public sealed record PlaybackResult(PlaybackOutcome Outcome, int Iterations, int Stalls, string Reason, Exception? Error = null, string? MessageKey = null);

/// <summary>An action cannot be played as recorded (its window is gone...): playback ends with this message and the action is not sent.</summary>
/// <param name="key">Localisation key.</param>
/// <param name="argument">What the message names.</param>
public sealed class PlaybackProblemException(string key, string argument) : Exception(argument)
{
    public string Key { get; } = key;
}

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

    /// <summary>Re-read interval of a pixel wait, in milliseconds (real time, independent of the playback speed).</summary>
    public const int PixelPollMs = 50;

    public const string PixelTimeoutKey = "State.PixelTimeout";
    public const string PixelReadFailedKey = "State.PixelReadFailed";
    public const string ReleaseKeysKey = "Pause.ReleaseKeys";

    /// <summary>Reads screen pixels for pixel waits; null = a macro with a pixel wait fails.</summary>
    public IPixelSource? Pixels { get; set; }

    /// <summary>Where a pixel wait reads now (the monitors may have changed); default: the stored point.</summary>
    public Func<PixelWaitAction, (PixelPoint? Point, string? ProblemKey)>? ResolvePixel { get; set; }

    /// <summary>Called right before an action, and before every part of a text, is sent; it throws <see cref="PlaybackProblemException"/> to end playback instead.</summary>
    public Action<MacroAction>? BeforeInput { get; set; }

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
            var pollTicks = Math.Max(1, clock.Frequency * PausePollMs / 1000);
            if (options.WaitForModifierRelease && !WaitForModifiersReleased(pollTicks))
            {
                return Result(PlaybackOutcome.Stopped);
            }

            scheduler.Start(clock.Now);
            var deadline = options.MaxDurationUs > 0
                ? (long)Int128.Min(long.MaxValue, scheduler.T0 + (Int128)options.MaxDurationUs * clock.Frequency / 1_000_000)
                : long.MaxValue;
            Span<InputEvent> buffer = stackalloc InputEvent[4];
            long iterationBase = 0;
            var hasPixelWait = actions.Any(a => a is PixelWaitAction);
            var repeatGap = Math.Max(1, clock.Frequency * PixelPollMs / 1000);
            while (options.Loops == 0 || iterations < options.Loops)
            {
                var iterationStart = clock.Now;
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

                    if (actions[i] is PixelWaitAction wait)
                    {
                        if (WaitForPixel(wait, scheduler, deadline, pollTicks) is { } end)
                        {
                            return end with { Iterations = iterations, Stalls = scheduler.Stalls };
                        }

                        continue;
                    }

                    if (actions[i] is TypeTextAction text)
                    {
                        if (TypeText(text, scheduler, deadline, pollTicks, options) is { } end)
                        {
                            return end with { Iterations = iterations, Stalls = scheduler.Stalls };
                        }

                        Sent?.Invoke(now);
                        continue;
                    }

                    BeforeInput?.Invoke(actions[i]);
                    var n = Filter(buffer[..translator.Translate(actions[i], buffer)], options.OwnHotkeyVks, options.OwnChords);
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

                // A repeat of a macro with a colour wait starts at least one poll after the previous one: a colour that matches at once
                // never turns a short loop into a busy loop (reads and clicks as fast as possible). The schedule moves with the gap.
                if (hasPixelWait && (options.Loops == 0 || iterations < options.Loops) && clock.Now < iterationStart + repeatGap)
                {
                    scheduler.Pause(clock.Now);
                    if (!waiter.WaitUntil(Math.Min(deadline, iterationStart + repeatGap)) || CheckStop())
                    {
                        return Result(PlaybackOutcome.Stopped);
                    }

                    scheduler.Resume(clock.Now);
                }
            }

            return Result(PlaybackOutcome.Completed);
        }
        catch (PlaybackProblemException p)
        {
            return new PlaybackResult(PlaybackOutcome.Failed, iterations, scheduler.Stalls, p.Message, null, p.Key);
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

    private int Filter(Span<InputEvent> events, IReadOnlySet<int> ownHotkeys, IReadOnlySet<Hotkey> ownChords)
    {
        if (ownHotkeys.Count == 0 && ownChords.Count == 0)
        {
            return events.Length;
        }

        var n = 0;
        foreach (var e in events)
        {
            if (e.Kind == InputKind.Key && (ownHotkeys.Contains(e.Vk) || (e.Down && ownChords.Count > 0 && ownChords.Contains(new Hotkey(e.Vk, held.HeldModifiers())))))
            {
                continue;
            }

            events[n++] = e;
        }

        return n;
    }

    /// <summary>The play shortcut may still be held: start only after Ctrl, Shift, Alt and Win are up. False = stopped meanwhile.</summary>
    private bool WaitForModifiersReleased(long pollTicks)
    {
        var told = false;
        while (ModifierHeld())
        {
            if (!told)
            {
                Paused?.Invoke(ReleaseKeysKey);
                told = true;
            }

            if (!waiter.WaitUntil(clock.Now + pollTicks) || CheckStop())
            {
                return false;
            }
        }

        if (told)
        {
            Resumed?.Invoke();
        }

        return true;

        bool ModifierHeld()
        {
            foreach (var vk in (ReadOnlySpan<int>)[0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C])
            {
                if (physical.IsPhysicallyDown(vk))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Characters per call and milliseconds between calls of typed text: about 400 characters a second, whatever the playback speed.</summary>
    public const int TextBatch = 4;
    public const int TextIntervalMs = 10;

    /// <summary>Types a text in small calls that press and release every character, so a stop between two calls leaves nothing held.
    /// The schedule stands still meanwhile: the next action keeps its distance to the END of the text. Null = go on.</summary>
    private PlaybackResult? TypeText(TypeTextAction action, Scheduler scheduler, long deadline, long pausePollTicks, PlaybackOptions options)
    {
        var text = action.Text;
        scheduler.Pause(clock.Now);
        var interval = Math.Max(1, clock.Frequency * TextIntervalMs / 1000);
        Span<InputEvent> buffer = stackalloc InputEvent[HeldInputSet.MaxBatch];
        var i = 0;
        while (i < text.Length)
        {
            if (CheckStop())
            {
                return new PlaybackResult(PlaybackOutcome.Stopped, 0, 0, stop.Reason);
            }

            if (Pauses?.PauseReason() is { } reason)
            {
                if (!WaitWhilePaused(scheduler, reason, deadline, pausePollTicks, moveSchedule: false))
                {
                    return new PlaybackResult(PlaybackOutcome.Stopped, 0, 0, stop.Reason);
                }

                continue;
            }

            if (clock.Now >= deadline)
            {
                return new PlaybackResult(PlaybackOutcome.LimitReached, 0, 0, "The time limit was reached.");
            }

            BeforeInput?.Invoke(action);
            var n = 0;
            for (var units = 0; units < TextBatch && i < text.Length; units++)
            {
                var c = text[i++];
                if (c is '\n' or '\t')
                {
                    // Programs react to the key, not to the character; the rest waits, because the key may move the focus.
                    var (vk, scan) = c == '\n' ? (0x0D, 0x1C) : (0x09, 0x0F);
                    buffer[n++] = InputEvent.Key(vk, scan, false, true);
                    buffer[n++] = InputEvent.Key(vk, scan, false, false);
                    break;
                }

                buffer[n++] = InputEvent.Unicode(c, true);
                buffer[n++] = InputEvent.Unicode(c, false);
                if (char.IsHighSurrogate(c) && i < text.Length)
                {
                    c = text[i++]; // both halves in the same call
                    buffer[n++] = InputEvent.Unicode(c, true);
                    buffer[n++] = InputEvent.Unicode(c, false);
                }
            }

            n = Filter(buffer[..n], options.OwnHotkeyVks, options.OwnChords);
            if (!held.Send(sink, buffer[..n], stop))
            {
                return stop.IsSet
                    ? new PlaybackResult(PlaybackOutcome.Stopped, 0, 0, stop.Reason)
                    : new PlaybackResult(PlaybackOutcome.Blocked, 0, 0, "Windows blocked the input (a window with higher privileges?).");
            }

            if (!waiter.WaitUntil(Math.Min(deadline, clock.Now + interval)))
            {
                return new PlaybackResult(PlaybackOutcome.Stopped, 0, 0, stop.Reason);
            }
        }

        scheduler.Resume(clock.Now);
        return null;
    }

    /// <summary>A pixel wait: the schedule stands still, the pixel is read every <see cref="PixelPollMs"/> ms of real time, paused time
    /// (lock screen, UAC) neither reads nor counts towards the limit, and afterwards the schedule moves by the whole wait, so the next
    /// actions keep their spacing. Null = go on; otherwise how the playback ends.</summary>
    private PlaybackResult? WaitForPixel(PixelWaitAction wait, Scheduler scheduler, long deadline, long pausePollTicks)
    {
        scheduler.Pause(clock.Now);
        var poll = Math.Max(1, clock.Frequency * PixelPollMs / 1000);
        var limit = (long)((Int128)wait.TimeoutMs * clock.Frequency / 1000);
        long active = 0;
        var mark = clock.Now;
        while (true)
        {
            if (CheckStop())
            {
                return Ended(PlaybackOutcome.Stopped, stop.Reason);
            }

            if (Pauses?.PauseReason() is { } reason)
            {
                if (!WaitWhilePaused(scheduler, reason, deadline, pausePollTicks, moveSchedule: false))
                {
                    return Ended(PlaybackOutcome.Stopped, stop.Reason);
                }

                mark = clock.Now;
                continue;
            }

            var now = clock.Now;
            if (now >= deadline)
            {
                return Ended(PlaybackOutcome.LimitReached, "The time limit was reached.");
            }

            active += now - mark;
            mark = now;
            var (point, problem) = ResolvePixel?.Invoke(wait) ?? (new PixelPoint(wait.X, wait.Y), null);
            if (problem is not null || point is not { } p)
            {
                return Ended(PlaybackOutcome.Failed, "The monitor of a pixel wait is missing or changed.", problem ?? PixelMapper.MonitorMissing);
            }

            if (Pixels is null || !Pixels.TryRead(p.X, p.Y, out var rgb))
            {
                return Ended(PlaybackOutcome.Failed, "The screen pixel could not be read.", PixelReadFailedKey);
            }

            if (wait.Matches(rgb))
            {
                break;
            }

            if (active >= limit)
            {
                if (wait.OnTimeout == PixelTimeoutAction.Stop)
                {
                    return Ended(PlaybackOutcome.Stopped, "A pixel wait reached its time limit.", PixelTimeoutKey);
                }

                break;
            }

            if (!waiter.WaitUntil(Math.Min(deadline, clock.Now + Math.Min(poll, limit - active))) || CheckStop())
            {
                return Ended(PlaybackOutcome.Stopped, stop.Reason);
            }
        }

        scheduler.Resume(clock.Now);
        return null;

        static PlaybackResult Ended(PlaybackOutcome outcome, string reason, string? key = null) => new(outcome, 0, 0, reason, null, key);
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
    private bool WaitWhilePaused(Scheduler scheduler, string reason, long deadline, long pollTicks, bool moveSchedule = true)
    {
        held.ReleaseAll(sink, physical);
        if (moveSchedule)
        {
            scheduler.Pause(clock.Now);
        }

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

        if (moveSchedule)
        {
            scheduler.Resume(clock.Now);
        }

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
