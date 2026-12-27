using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class SmoothMoveTests
{
    private static readonly MonitorInfo Screen = new("m", new PixelRect(0, 0, 1920, 1080), 96, true);

    /// <summary>Every call takes time, like SendInput with other programs' hooks in the way.</summary>
    private sealed class SlowSink(FakeClock clock, long costUs) : IInputSink
    {
        public List<(long Us, InputEvent Event)> Sent { get; } = [];

        public int Send(ReadOnlySpan<InputEvent> events)
        {
            foreach (var e in events)
            {
                Sent.Add(((clock.Now - 1_000_000) / 10, e));
            }

            clock.Now += costUs * 10;
            return events.Length;
        }
    }

    private static (PlaybackResult Result, List<(long Us, InputEvent Event)> Sent) Play(IReadOnlyList<MacroAction> actions, bool game, long costUs = 0, int speed = 1000, int stallAt = -1, long stallMs = 0)
    {
        var clock = new FakeClock();
        using var stop = new StopFlag();
        var sink = new SlowSink(clock, costUs);
        var waiter = new FakeWaiter(clock, stop) { StallAt = stallAt, StallTicks = clock.Ms(stallMs) };
        var engine = new PlaybackEngine(clock, waiter, sink, stop, new HeldInputSet(), new FakePhysical());
        var result = engine.Run(actions, new ActionTranslator(a => a is MouseMoveAction m ? (m.Target.X, m.Target.Y) : (((MouseButtonAction)a).Target.X, 0), game), new PlaybackOptions { SpeedPermille = speed });
        return (result, sink.Sent);
    }

    private static MouseMoveAction Move(long us, int x) => new(us, MouseTarget.FromScreen(x, 0, Screen));

    [Fact]
    public void M2_066_A_fast_mouse_never_delays_the_click_after_it()
    {
        // 8000 moves a second for one second, 0.2 ms per call: sending each one would take 1.6 s.
        var actions = Enumerable.Range(0, 8000).Select(i => (MacroAction)Move(i * 125, i)).ToList();
        actions.Add(new MouseButtonAction(1_000_000, MouseButton.Left, true, MouseTarget.FromScreen(7999, 0, Screen)));
        actions.Add(new MouseButtonAction(1_050_000, MouseButton.Left, false, MouseTarget.FromScreen(7999, 0, Screen)));
        var (result, sent) = Play(actions, game: false, costUs: 200);
        Assert.Equal((PlaybackOutcome.Completed, 0), (result.Outcome, result.Stalls));
        Assert.InRange(sent.First(s => s.Event.Kind == InputKind.Button).Us, 1_000_000, 1_000_500);
        var moves = sent.Where(s => s.Event.Kind == InputKind.MoveAbsolute).ToList();
        Assert.InRange(moves.Count, 1000, 2100);
        Assert.All(moves, m => Assert.InRange(m.Us - (Math.Min(m.Event.X, 7999) * 125L), 0, m.Event.X == 7999 ? 51_000 : 500)); // the place that belongs to this moment
        Assert.Equal(7999, moves[^1].Event.X);
    }

    [Fact]
    public void M2_066_A_normal_mouse_keeps_every_move()
    {
        var actions = Enumerable.Range(0, 500).Select(i => (MacroAction)Move((i * 1000) + (i % 2 * 300), i)).ToList();
        var (_, sent) = Play(actions, game: false, costUs: 100);
        Assert.Equal(Enumerable.Range(0, 500), sent.Select(s => s.Event.X));
    }

    [Fact]
    public void M2_066_After_a_short_stall_the_newest_place_is_sent_and_no_key_is_lost()
    {
        var actions = Enumerable.Range(0, 40).Select(i => (MacroAction)Move(i * 1000, i)).ToList();
        actions.Insert(21, new KeyAction(20_000, 0x41, 0x1E, false, true));
        actions.Insert(24, new KeyAction(22_500, 0x41, 0x1E, false, false));
        var (_, sent) = Play(actions, game: false, stallAt: 10, stallMs: 20);
        var late = sent.Where(s => s.Us == 30_000).Select(s => s.Event).ToList();
        Assert.Equal([InputKind.MoveAbsolute, InputKind.Key, InputKind.MoveAbsolute, InputKind.Key, InputKind.MoveAbsolute], late.Select(e => e.Kind));
        Assert.Equal([20, 22, 30], late.Where(e => e.Kind == InputKind.MoveAbsolute).Select(e => e.X));
    }

    [Fact]
    public void M2_066_Late_camera_moves_are_added_up_exactly()
    {
        var actions = Enumerable.Range(0, 4000).Select(i => (MacroAction)new MouseDeltaAction(i * 125, (i % 7) - 2, 1 - (i % 3))).ToList();
        var (result, sent) = Play(actions, game: true, costUs: 300);
        Assert.Equal(0, result.Stalls);
        Assert.Equal(actions.Cast<MouseDeltaAction>().Sum(d => d.Dx), sent.Sum(s => s.Event.X));
        Assert.Equal(actions.Cast<MouseDeltaAction>().Sum(d => d.Dy), sent.Sum(s => s.Event.Y));
        Assert.InRange(sent[^1].Us, 499_000, 501_000);
    }

    [Fact]
    public void M2_067_A_coarse_camera_step_is_spread_over_its_own_time()
    {
        var (_, sent) = Play([new MouseDeltaAction(0, 5, 0), new MouseDeltaAction(8000, 41, -9), new MouseDeltaAction(16_000, -40, 0)], game: true);
        Assert.Equal([0, 2000, 4000, 6000, 8000, 10_000, 12_000, 14_000, 16_000], sent.Select(s => s.Us));
        Assert.Equal((41, -9), (sent.Skip(1).Take(4).Sum(s => s.Event.X), sent.Skip(1).Take(4).Sum(s => s.Event.Y)));
        Assert.All(sent.Skip(1).Take(4), s => Assert.InRange(s.Event.X, 10, 11));
        Assert.Equal(-40, sent.Skip(5).Sum(s => s.Event.X));
    }

    [Theory]
    [InlineData(500, 8)]
    [InlineData(1000, 4)]
    [InlineData(4000, 1)]
    public void M2_067_The_steps_follow_the_playback_speed(int speed, int parts)
    {
        var (_, sent) = Play([new MouseDeltaAction(0, 1, 0), new MouseDeltaAction(8000, 80, 0)], game: true, speed: speed);
        Assert.Equal(1 + parts, sent.Count);
        Assert.Equal(81, sent.Sum(s => s.Event.X));
        Assert.Equal(8000 * 1000 / speed, sent[^1].Us);
    }

    [Fact]
    public void M2_067_A_click_keeps_its_place_and_time_and_a_still_mouse_stays_still()
    {
        var at = MouseTarget.FromScreen(0, 0, Screen);
        var (_, sent) = Play(
            [
                new MouseDeltaAction(0, 10, 0),
                new MouseButtonAction(5000, MouseButton.Left, true, at),
                new MouseDeltaAction(8000, 30, 0),
                new MouseButtonAction(8000, MouseButton.Left, false, at),
                new MouseDeltaAction(200_000, 30, 0), // the first step after a rest: nothing moves during the rest
                new MouseDeltaAction(208_000, 1, 1),  // too small to divide
            ],
            game: true);
        var down = sent.FindIndex(s => s.Event is { Kind: InputKind.Button, Down: true });
        Assert.Equal((5000, 10), (sent[down].Us, sent.Take(down).Sum(s => s.Event.X)));
        var up = sent.FindIndex(s => s.Event is { Kind: InputKind.Button, Down: false });
        Assert.Equal((8000, 40), (sent[up].Us, sent.Take(up).Where(s => s.Event.Kind == InputKind.MoveRelative).Sum(s => s.Event.X)));
        Assert.Equal([200_000, 208_000], sent.Skip(up + 1).Select(s => s.Us));
    }
}
