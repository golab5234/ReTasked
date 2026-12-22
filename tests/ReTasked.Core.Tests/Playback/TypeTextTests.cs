using ReTasked.Core.Helper;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class TypeTextTests
{
    private static string Typed(IEnumerable<InputEvent> events) => string.Concat(events.Where(e => e.Down).Select(e =>
        e.Kind == InputKind.Unicode ? ((char)e.Scan).ToString() : e.Vk == 0x0D ? "\n" : e.Vk == 0x09 ? "\t" : "?"));

    private sealed class Pause : IPauseSource
    {
        public bool On { get; set; }

        public string? PauseReason() => On ? "Secure desktop" : null;
    }

    [Fact]
    public void M2_053_The_whole_text_arrives_in_order_with_every_character_released()
    {
        var text = "Za\u017C\u00F3\u0142\u0107\t\U0001F600ll\n" + string.Concat(Enumerable.Range(0, 5000).Select(i => (char)('a' + (i % 26)))) + "\U0001F4A9";
        var rig = new Rig();
        Assert.Equal(PlaybackOutcome.Completed, rig.Run([new TypeTextAction(0, text)]).Outcome);
        Assert.Equal(text, Typed(rig.Sink.Events));
        Assert.Equal(rig.Sink.Events.Count(e => e.Down), rig.Sink.Events.Count(e => !e.Down));
        Assert.True(rig.Sink.NothingHeld);
        Assert.Equal(0, rig.Held.Count);
        Assert.All(rig.Sink.CallSizes, s => Assert.InRange(s, 1, HeldInputSet.MaxBatch));
    }

    [Fact]
    public void M2_053_A_surrogate_pair_is_never_split_over_two_calls()
    {
        var rig = new Rig();
        rig.Run([new TypeTextAction(0, "abc" + string.Concat(Enumerable.Repeat("\U0001F600", 9)))]);
        var at = 0;
        foreach (var size in rig.Sink.CallSizes)
        {
            var downs = rig.Sink.Events.Skip(at).Take(size).Where(e => e.Down).Select(e => (char)e.Scan).ToList();
            Assert.Equal(downs.Count(char.IsHighSurrogate), downs.Count(char.IsLowSurrogate));
            at += size;
        }
    }

    [Fact]
    public void M2_053_The_next_action_keeps_its_distance_to_the_end_of_the_text()
    {
        var rig = new Rig();
        rig.Run([new TypeTextAction(0, new string('a', 400)), new KeyAction(50_000, 0x42, 0x30, false, true), new KeyAction(60_000, 0x42, 0x30, false, false)]);
        Assert.InRange(rig.SendTimes[1] - rig.SendTimes[0], rig.Clock.Ms(1000), rig.Clock.Ms(1100)); // 100 calls x 10 ms + 50 ms
        Assert.Equal(rig.Clock.Ms(10), rig.SendTimes[2] - rig.SendTimes[1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(23)]
    public void M2_053_Stop_in_the_middle_ends_the_text_and_leaves_nothing_held(int stopAt)
    {
        var rig = new Rig();
        rig.Sink.StopAt = stopAt;
        var result = rig.Run([new KeyAction(0, 0xA0, 0x2A, false, true), new TypeTextAction(0, new string('a', 1000))]);
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.True(rig.Sink.NothingHeld);
        Assert.True(rig.Sink.Events.Count <= stopAt + HeldInputSet.MaxBatch, "Typing went on after the stop.");
    }

    [Fact]
    public void M2_053_A_call_Windows_cuts_in_half_ends_as_blocked_with_the_pressed_character_released()
    {
        var rig = new Rig();
        rig.Sink.AcceptLimit = 9; // the second call is cut after a press
        Assert.Equal(PlaybackOutcome.Blocked, rig.Run([new TypeTextAction(0, "abcdefgh")]).Outcome);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M2_053_A_pause_in_the_middle_goes_on_with_the_next_character()
    {
        var rig = new Rig();
        var pause = new Pause();
        rig.Engine.Pauses = pause;
        rig.Waiter.OnWait = n => pause.On = n is >= 10 and < 20;
        var sentWhilePaused = 0;
        rig.Engine.Paused = _ => sentWhilePaused = -rig.Sink.Events.Count;
        rig.Engine.Resumed = () => sentWhilePaused += rig.Sink.Events.Count;
        var text = string.Concat(Enumerable.Range(0, 200).Select(i => (char)('0' + (i % 10))));
        Assert.Equal(PlaybackOutcome.Completed, rig.Run([new TypeTextAction(0, text)]).Outcome);
        Assert.Equal(text, Typed(rig.Sink.Events));
        Assert.Equal(0, sentWhilePaused);
    }

    [Fact]
    public void M2_053_The_time_limit_ends_a_long_text()
    {
        var rig = new Rig();
        var result = rig.Run([new TypeTextAction(0, new string('a', 100_000))], new PlaybackOptions { MaxDurationUs = 1_000_000 });
        Assert.Equal(PlaybackOutcome.LimitReached, result.Outcome);
        Assert.True(rig.Sink.Events.Count < 1000);
    }

    [Fact]
    public void M2_053_The_stop_key_is_polled_while_typing()
    {
        var rig = new Rig();
        rig.Engine.StopKeyProbe = () => rig.Sink.Events.Count >= 40;
        Assert.Equal(PlaybackOutcome.Stopped, rig.Run([new TypeTextAction(0, new string('a', 1000))]).Outcome);
        Assert.Equal(40, rig.Sink.Events.Count);
    }

    [Fact]
    public void M2_053_Enter_in_a_text_never_completes_a_shortcut_of_the_program()
    {
        var rig = new Rig();
        var options = new PlaybackOptions { OwnChords = new HashSet<Hotkey> { new(0x0D, HotkeyModifiers.Control) } };
        rig.Run([new KeyAction(0, 0xA2, 0x1D, false, true), new TypeTextAction(0, "a\nb"), new KeyAction(10, 0xA2, 0x1D, false, false)], options);
        Assert.DoesNotContain(rig.Sink.Events, e => e.Vk == 0x0D);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M2_053_The_elevated_helper_accepts_characters_and_refuses_malformed_ones()
    {
        InputEvent[] events = [InputEvent.Unicode('\u017C', true), InputEvent.Unicode('\u017C', false), InputEvent.Unicode('\uD83D', true)];
        var payload = HelperProtocol.EncodeEvents(events);
        Assert.Equal(events, HelperProtocol.DecodeEvents(payload));
        payload[4] = 0x41; // a key code together with a character
        Assert.Null(HelperProtocol.DecodeEvents(payload));
        payload[4] = 0;
        payload[0] = (byte)InputKind.Unicode + 1;
        Assert.Null(HelperProtocol.DecodeEvents(payload));
    }

    [Fact]
    public void M2_053_A_release_without_its_press_is_still_never_sent()
    {
        var held = new HeldInputSet();
        var sink = new TrackingSink();
        using var stop = new StopFlag();
        held.Send(sink, [InputEvent.Unicode('a', false), InputEvent.Key(0x41, 0x1E, false, false)], stop);
        Assert.Empty(sink.Events);
        held.Send(sink, [InputEvent.Unicode('a', true), InputEvent.Unicode('a', false), InputEvent.Unicode('a', false)], stop);
        Assert.Equal(2, sink.Events.Count);
    }
}
