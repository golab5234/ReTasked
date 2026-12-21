using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class PixelWaitTests
{
    private const int VkA = 0x41, VkB = 0x42, VkR = 0x52, VkLControl = 0xA2;
    private const int Red = 0xFF0000, Black = 0x000000;
    private static readonly MonitorInfo Screen = new("\\\\.\\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true);

    private static KeyAction Key(long ms, int vk, bool down) => new(ms * 1000, vk, vk & 0x7F, false, down);

    private static PixelWaitAction Wait(long ms, int timeoutMs = 1000, PixelTimeoutAction onTimeout = PixelTimeoutAction.Stop, int tolerance = 10) =>
        new(ms * 1000, 100, 200, Screen, Red, tolerance, timeoutMs, onTimeout, hdr: false);

    /// <summary>The screen as a function of time (null = the read fails); every read is logged.</summary>
    private sealed class FakeScreen(FakeClock clock, Func<long, int?> colourAt) : IPixelSource
    {
        public List<(long At, int X, int Y)> Reads { get; } = [];

        public bool TryRead(int x, int y, out int rgb)
        {
            Reads.Add((clock.Now, x, y));
            var c = colourAt(clock.Now);
            rgb = c ?? 0;
            return c is not null;
        }
    }

    private sealed class Pause : IPauseSource
    {
        public bool On { get; set; }

        public string? PauseReason() => On ? "Secure desktop" : null;
    }

    private sealed class SwitchPhysical : IPhysicalKeyState
    {
        public HashSet<int> Down { get; } = [];

        public bool IsPhysicallyDown(int vk) => Down.Contains(vk);
    }

    private static (Rig Rig, FakeScreen Screen) Setup(Func<long, long, int?> colour)
    {
        var rig = new Rig();
        var start = rig.Clock.Now;
        var screen = new FakeScreen(rig.Clock, now => colour(start, now));
        rig.Engine.Pixels = screen;
        return (rig, screen);
    }

    [Fact]
    public void M2_047_The_wait_ends_when_the_colour_appears_and_later_actions_keep_their_spacing()
    {
        // The colour turns red 1 s after the start; the wait is due at 100 ms; the next key is 300 ms after the wait.
        var (rig, screen) = Setup((start, now) => now - start >= 10_000_000 ? 0xF8040A : Black);
        var result = rig.Run([Key(0, VkA, true), Key(50, VkA, false), Wait(100), Key(400, VkB, true), Key(410, VkB, false)]);
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.All(screen.Reads, r => Assert.Equal((100, 200), (r.X, r.Y)));
        var gaps = screen.Reads.Zip(screen.Reads.Skip(1), (a, b) => b.At - a.At).ToList();
        Assert.All(gaps, g => Assert.Equal(rig.Clock.Ms(PlaybackEngine.PixelPollMs), g));
        var matchedAt = screen.Reads[^1].At;
        Assert.Equal(matchedAt + rig.Clock.Ms(300), rig.SendTimes[2]); // no burst: B comes 300 ms after the wait, as recorded
        Assert.Equal(rig.Clock.Ms(10), rig.SendTimes[3] - rig.SendTimes[2]);
    }

    [Fact]
    public void M2_047_Timeout_stops_by_default_and_continues_when_asked()
    {
        var (rig, screen) = Setup((_, _) => Black);
        var stopped = rig.Run([Key(0, VkA, true), Wait(10, timeoutMs: 1000), Key(20, VkA, false)]);
        Assert.Equal(PlaybackOutcome.Stopped, stopped.Outcome);
        Assert.Equal(PlaybackEngine.PixelTimeoutKey, stopped.MessageKey);
        Assert.Equal(rig.Clock.Ms(1000), screen.Reads[^1].At - screen.Reads[0].At);
        Assert.True(rig.Sink.NothingHeld); // ReleaseAll on the way out

        var (go, goScreen) = Setup((_, _) => Black);
        var done = go.Run([Wait(10, timeoutMs: 500, onTimeout: PixelTimeoutAction.Continue), Key(20, VkB, true), Key(30, VkB, false)]);
        Assert.Equal(PlaybackOutcome.Completed, done.Outcome);
        Assert.Equal(goScreen.Reads[^1].At + go.Clock.Ms(10), go.SendTimes[0]);
    }

    [Fact]
    public void M2_047_A_failed_read_is_an_error_and_releases_what_was_held()
    {
        var (rig, _) = Setup((start, now) => now - start >= 2_000_000 ? null : Black);
        var result = rig.Run([Key(0, VkA, true), Wait(10), Key(5000, VkA, false)]);
        Assert.Equal(PlaybackOutcome.Failed, result.Outcome);
        Assert.Equal(PlaybackEngine.PixelReadFailedKey, result.MessageKey);
        Assert.True(rig.Sink.NothingHeld);
        Assert.Single(rig.Sink.Events, e => e.Vk == VkA && e.Down);
    }

    [Fact]
    public void M2_047_Stop_during_the_wait_ends_at_once()
    {
        var (rig, screen) = Setup((_, _) => Black);
        rig.Waiter.OnWait = i =>
        {
            if (screen.Reads.Count == 3)
            {
                rig.Stop.Request(StopMode.Immediately, "Emergency stop key");
            }
        };
        var result = rig.Run([Key(0, VkA, true), Wait(10, timeoutMs: 30_000), Key(20, VkA, false)]);
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.Equal(3, screen.Reads.Count);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M2_047_Paused_time_neither_reads_nor_counts_and_speed_does_not_change_the_limit()
    {
        var (rig, screen) = Setup((_, _) => Black);
        var pause = new Pause();
        rig.Engine.Pauses = pause;
        var pausedFrom = 0L;
        var pausedTo = 0L;
        rig.Waiter.OnWait = _ =>
        {
            if (screen.Reads.Count == 4 && pausedFrom == 0)
            {
                pause.On = true;
                pausedFrom = rig.Clock.Now;
            }
            else if (pause.On && rig.Clock.Now - pausedFrom >= rig.Clock.Ms(5000))
            {
                pause.On = false;
                pausedTo = rig.Clock.Now;
            }
        };
        var result = rig.Run([Wait(10, timeoutMs: 1000)], new PlaybackOptions { SpeedPermille = 4000 });
        Assert.Equal(PlaybackEngine.PixelTimeoutKey, result.MessageKey);
        Assert.DoesNotContain(screen.Reads, r => r.At > pausedFrom && r.At < pausedTo);
        var total = screen.Reads[^1].At - screen.Reads[0].At;
        Assert.True(pausedTo > pausedFrom);
        var active = total - (pausedTo - pausedFrom);
        Assert.InRange(active, rig.Clock.Ms(1000 - PlaybackEngine.PixelPollMs), rig.Clock.Ms(1000 + PlaybackEngine.PixelPollMs));
    }

    [Fact]
    public void M2_047_A_missing_or_changed_monitor_stops_with_its_reason()
    {
        var (rig, screen) = Setup((_, _) => Red);
        rig.Engine.ResolvePixel = w => PixelMapper.Resolve(w, new MonitorLayout([new MonitorInfo("\\\\.\\DISPLAY2", new PixelRect(1920, 0, 2560, 1440), 96, true)]));
        var result = rig.Run([Key(0, VkA, true), Wait(10)]);
        Assert.Equal(PlaybackOutcome.Failed, result.Outcome);
        Assert.Equal(PixelMapper.MonitorMissing, result.MessageKey);
        Assert.Empty(screen.Reads);
        Assert.True(rig.Sink.NothingHeld);

        var wait = Wait(0);
        var moved = new MonitorLayout([new MonitorInfo(Screen.Id, new PixelRect(-1920, 0, 1920, 1080), 96, false), new MonitorInfo("B", new PixelRect(0, 0, 2560, 1440), 96, true)]);
        Assert.Equal(new PixelPoint(-1820, 200), PixelMapper.Resolve(wait, moved).Point);
        var scaled = new MonitorLayout([new MonitorInfo(Screen.Id, Screen.Bounds, 144, true)]);
        Assert.Equal(PixelMapper.MonitorChanged, PixelMapper.Resolve(wait, scaled).ProblemKey);
        var resized = new MonitorLayout([new MonitorInfo(Screen.Id, new PixelRect(0, 0, 2560, 1440), 96, true)]);
        Assert.Equal(PixelMapper.MonitorChanged, PixelMapper.Resolve(wait, resized).ProblemKey);
        var renumbered = new MonitorLayout([new MonitorInfo("\\\\.\\DISPLAY7", Screen.Bounds, 96, true)]);
        Assert.Equal(new PixelPoint(100, 200), PixelMapper.Resolve(wait, renumbered).Point);
    }

    [Fact]
    public void M2_047_A_macro_with_a_pixel_wait_and_no_reader_fails_instead_of_skipping_it()
    {
        var rig = new Rig();
        var result = rig.Run([Wait(0), Key(10, VkA, true), Key(20, VkA, false)]);
        Assert.Equal(PlaybackOutcome.Failed, result.Outcome);
        Assert.Empty(rig.Sink.Events);
    }

    [Fact]
    public void M2_044_Playback_waits_until_the_shortcut_modifiers_are_released()
    {
        var clock = new FakeClock();
        using var stop = new StopFlag();
        var sink = new TrackingSink();
        var physical = new SwitchPhysical();
        physical.Down.Add(VkLControl);
        var waiter = new FakeWaiter(clock, stop);
        var engine = new PlaybackEngine(clock, waiter, sink, stop, new HeldInputSet(), physical);
        var paused = new List<string>();
        engine.Paused = paused.Add;
        var start = clock.Now;
        waiter.OnWait = i =>
        {
            if (i == 5)
            {
                physical.Down.Clear();
            }
        };
        var sent = new List<long>();
        engine.Sent = sent.Add;
        var result = engine.Run([Key(0, VkA, true), Key(10, VkA, false)], Rig.Desktop, new PlaybackOptions { WaitForModifierRelease = true });
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal([PlaybackEngine.ReleaseKeysKey], paused);
        Assert.True(sent[0] - start >= clock.Ms(5 * PlaybackEngine.PausePollMs));
    }

    [Fact]
    public void M2_044_The_chord_is_not_replayed_but_its_bare_letter_is()
    {
        var rig = new Rig();
        var options = new PlaybackOptions { OwnChords = new HashSet<Hotkey> { new(VkR, HotkeyModifiers.Control) } };
        var result = rig.Run(
            [Key(0, VkLControl, true), Key(10, VkR, true), Key(20, VkR, false), Key(30, VkLControl, false), Key(40, VkR, true), Key(50, VkR, false)],
            options);
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal(
            [(VkLControl, true), (VkLControl, false), (VkR, true), (VkR, false)],
            rig.Sink.Events.Select(e => (e.Vk, e.Down)).ToList());
    }

    [Fact]
    public void M2_047_Repeats_of_a_macro_with_a_wait_are_at_least_one_poll_apart_so_a_matching_colour_never_spins()
    {
        // Loop: wait (matches at once) then a click-like key, all at 0 ms. Without a gap every repeat would run at the same instant.
        var (rig, screen) = Setup((_, _) => Red);
        var result = rig.Run([Wait(0), Key(0, VkA, true), Key(0, VkA, false)], new PlaybackOptions { Loops = 5 });
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal(5, screen.Reads.Count);
        var gaps = screen.Reads.Zip(screen.Reads.Skip(1), (a, b) => b.At - a.At).ToList();
        Assert.All(gaps, g => Assert.True(g >= rig.Clock.Ms(PlaybackEngine.PixelPollMs), $"repeat {g} ticks apart"));
        var presses = rig.SendTimes.Where((_, n) => n % 2 == 0).ToList();
        Assert.Equal(5, presses.Count);
        Assert.All(presses.Zip(presses.Skip(1), (a, b) => b - a), g => Assert.True(g >= rig.Clock.Ms(PlaybackEngine.PixelPollMs)));
    }
}
