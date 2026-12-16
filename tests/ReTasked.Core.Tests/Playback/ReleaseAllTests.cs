using FsCheck;
using FsCheck.Fluent;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class ReleaseAllTests
{
    private static readonly MonitorInfo Mon = new(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true);

    private static KeyAction Key(long ms, int vk, bool down, int scan = 0x1E, bool ext = false) => new(ms * 1000, vk, scan, ext, down);

    private static MouseButtonAction Button(long ms, MouseButton b, bool down) => new(ms * 1000, b, down, MouseTarget.FromScreen(10, 10, Mon));

    [Fact]
    public void M1_003_ReleaseAll_on_stop()
    {
        var actions = new MacroAction[] { Key(0, 0xA0, true, 0x2A), Key(10, 0x41, true), Button(20, MouseButton.Left, true), Key(30, 0x41, false), Key(1000, 0xA0, false, 0x2A) };
        var rig = new Rig();
        rig.Waiter.OnWait = i => { if (i == 4) { rig.Stop.Request(StopMode.Immediately, "user"); } };
        var result = rig.Run(actions);

        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.True(rig.Sink.NothingHeld);
        Assert.Equal(0, rig.Held.Count);
    }

    [Fact]
    public void M1_003_ReleaseAll_on_error()
    {
        var actions = new MacroAction[] { Key(0, 0x11, true, 0x1D), Button(5, MouseButton.Right, true), Key(10, 0x43, true, 0x2E), Key(20, 0x43, false, 0x2E) };
        var rig = new Rig();
        rig.Sink.ThrowAt = 3; // the third event is the move of the button action, the fourth throws
        var result = rig.Run(actions);

        Assert.Equal(PlaybackOutcome.Failed, result.Outcome);
        Assert.NotNull(result.Error);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_003_ReleaseAll_when_input_is_blocked()
    {
        var actions = new MacroAction[] { Key(0, 0x12, true, 0x38), Key(10, 0x09, true, 0x0F), Key(20, 0x09, false, 0x0F), Key(30, 0x12, false, 0x38) };
        var rig = new Rig();
        rig.Sink.AcceptLimit = 1;
        var result = rig.Run(actions);

        Assert.Equal(PlaybackOutcome.Blocked, result.Outcome);
        Assert.Equal(0, rig.Held.Count);
    }

    [Fact]
    public void M1_003_ReleaseAll_restores_physically_held_modifiers_in_last_call()
    {
        var rig = new Rig(physicallyDown: [0xA2]);
        var stop = new StopFlag();
        var keys = Enumerable.Range(0, 20).Select(i => InputEvent.Key(0x41 + i, 0x10 + i, false, true)).ToArray();
        foreach (var chunk in keys.Chunk(16))
        {
            Assert.True(rig.Held.Send(rig.Sink, chunk, stop));
        }

        Assert.True(rig.Held.Send(rig.Sink, [InputEvent.Key(0xA2, 0x1D, false, true)], stop));
        var released = rig.Held.ReleaseAll(rig.Sink, rig.Physical);

        Assert.Equal(21, released);
        Assert.All(rig.Sink.CallSizes, n => Assert.InRange(n, 1, HeldInputSet.MaxBatch));
        var last = rig.Sink.Events[^1];
        Assert.Equal((0xA2, true), (last.Vk, last.Down)); // pressed again in the last call because the user holds it
        Assert.Equal(0, rig.Held.Count);
    }

    [Fact]
    public void M1_003_Release_of_a_key_we_do_not_hold_is_never_sent()
    {
        var rig = new Rig();
        var stop = new StopFlag();
        Assert.True(rig.Held.Send(rig.Sink, [InputEvent.Key(0x10, 0x2A, false, false), InputEvent.MouseButton(MouseButton.Left, false)], stop));
        Assert.Empty(rig.Sink.Events);
    }

    [Fact]
    public void M1_003_No_press_after_the_stop_flag()
    {
        var rig = new Rig();
        var stop = new StopFlag();
        stop.Request(StopMode.Immediately, "test");
        rig.Held.Send(rig.Sink, [InputEvent.Key(0x41, 0x1E, false, true), InputEvent.MoveRelative(3, 4)], stop);
        Assert.Equal([InputKind.MoveRelative], rig.Sink.Events.Select(e => e.Kind));
    }

    [Fact]
    public void M1_003_Exit_guard_releases_on_exit()
    {
        var rig = new Rig();
        rig.Held.Send(rig.Sink, [InputEvent.Key(0x5B, 0x5B, true, true), InputEvent.MouseButton(MouseButton.Middle, true)], rig.Stop);
        using var guard = ExitGuard.Install(rig.Held, rig.Sink, rig.Physical, rig.Stop);
        guard.ReleaseNow("Program exit");

        Assert.True(rig.Stop.IsSet);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_003_ReleaseAll_never_throws_when_the_sink_fails()
    {
        var rig = new Rig();
        rig.Held.Send(rig.Sink, [InputEvent.Key(0x41, 0x1E, false, true)], rig.Stop);
        rig.Sink.ThrowAt = rig.Sink.Events.Count;
        var released = rig.Held.ReleaseAll(rig.Sink, rig.Physical);
        Assert.Equal(1, released);
        Assert.Equal(0, rig.Held.Count);
    }

    [Fact]
    public void M1_003_ReleaseAll_fuzz_interrupt_at_every_event()
    {
        // Random macros of presses and releases; playback is interrupted at a random event by a stop, an exception or a block.
        var vks = new[] { 0x10, 0x11, 0x12, 0x41, 0x42, 0x5B, 0xA0, 0xA5 };
        var step = from kind in Gen.Choose(0, 1)
                   from index in Gen.Choose(0, vks.Length - 1)
                   from button in Gen.Choose(0, 4)
                   from down in Gen.Elements(true, true, false)
                   select (kind, index, button, down);
        var gen = from steps in Gen.ListOf(step).Where(s => s.Count > 0)
                  from cut in Gen.Choose(0, 200)
                  from how in Gen.Choose(0, 2)
                  select (steps, cut, how);

        Prop.ForAll(gen.ToArbitrary(), input =>
        {
            var (steps, cut, how) = input;
            var actions = steps.Select((s, i) => s.kind == 0
                ? (MacroAction)Key(i, vks[s.index], s.down, vks[s.index] & 0x7F)
                : Button(i, (MouseButton)s.button, s.down)).ToList();
            var rig = new Rig();
            switch (how)
            {
                case 0:
                    rig.Sink.StopAt = cut;
                    break;
                case 1:
                    rig.Sink.ThrowAt = cut;
                    break;
                default:
                    rig.Sink.AcceptLimit = cut;
                    break;
            }

            var result = rig.Run(actions);
            if (how == 2 && rig.Held.Count > 0)
            {
                // The block hit the exit path itself: refused releases stay tracked and the next ReleaseAll (foreground guard) sends them.
                rig.Held.ReleaseAll(rig.Sink, rig.Physical);
            }

            if (!rig.Sink.NothingHeld || rig.Held.Count != 0)
            {
                Assert.Fail($"how={how} cut={cut} outcome={result.Outcome} steps={string.Join(",", steps)} held={string.Join(",", rig.Sink.HeldKeys)}/{string.Join(",", rig.Sink.HeldButtons)}");
            }
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(2000));
    }
}
