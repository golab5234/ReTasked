using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class HelperStopTests
{
    /// <summary>Like the elevated helper: it sees the stop key itself, raises the stop and refuses the batch it was given.</summary>
    private sealed class StopKeySink(TrackingSink inner, StopFlag stop, int refuseCall) : IInputSink
    {
        private int _calls;

        public int Send(ReadOnlySpan<InputEvent> events)
        {
            if (_calls++ == refuseCall)
            {
                stop.Request(StopMode.Immediately, "Emergency stop key (input helper)");
                return 0;
            }

            return inner.Send(events);
        }
    }

    [Fact]
    public void M2_036_A_send_refused_because_the_stop_key_was_pressed_is_a_stop_not_a_block()
    {
        var clock = new FakeClock();
        using var stop = new StopFlag();
        var inner = new TrackingSink();
        var engine = new PlaybackEngine(clock, new FakeWaiter(clock, stop), new StopKeySink(inner, stop, refuseCall: 1), stop, new HeldInputSet(), new FakePhysical([]));
        var result = engine.Run(
            [new KeyAction(0, 0x41, 0x1E, false, true), new KeyAction(10_000, 0x42, 0x30, false, true), new KeyAction(20_000, 0x41, 0x1E, false, false)],
            Rig.Desktop,
            new PlaybackOptions());
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.True(inner.NothingHeld);
    }
}
