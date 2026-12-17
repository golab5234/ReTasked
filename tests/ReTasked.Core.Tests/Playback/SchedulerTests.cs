using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class SchedulerTests
{
    private static KeyAction Key(long ms, bool down) => new(ms * 1000, 0x41, 0x1E, false, down);

    [Fact]
    public void M1_002_Due_is_t0_plus_offset_over_speed()
    {
        var s = new Scheduler(10_000_000, speedPermille: 2000);
        s.Start(5_000);
        Assert.Equal(5_000 + 5_000_000, s.Due(1_000_000)); // 1 s at double speed = 0.5 s
        Assert.Equal(5_000 + 5_000_000 + 7, s.Due(1_000_000, jitterTicks: 7));
        Assert.Equal(50 * 10_000_000 / 1000, s.StallThresholdTicks);
    }

    [Fact]
    public void M1_002_Due_has_no_overflow_for_long_offsets()
    {
        var s = new Scheduler(10_000_000, speedPermille: 1);
        s.Start(0);
        var hundredHoursUs = 100L * 3600 * 1_000_000;
        Assert.Equal(hundredHoursUs * 10 * 1000, s.Due(hundredHoursUs));
    }

    [Fact]
    public void M1_002_Stall_over_50ms_reanchors_without_burst()
    {
        var actions = Enumerable.Range(0, 20).Select(i => Key(i * 10, i % 2 == 0)).ToList();
        var rig = new Rig(stallAt: 5, stallMs: 200);
        var result = rig.Run(actions);

        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Stalls);
        var t = rig.SendTimes;
        for (var i = 6; i < t.Count; i++)
        {
            // every event after the stall keeps the recorded 10 ms spacing: no catch-up burst
            Assert.Equal(rig.Clock.Ms(10), t[i] - t[i - 1]);
        }

        Assert.Equal(rig.Clock.Ms(210), t[5] - t[4]);
    }

    [Fact]
    public void M1_002_Lateness_under_threshold_does_not_reanchor()
    {
        var actions = Enumerable.Range(0, 10).Select(i => Key(i * 10, i % 2 == 0)).ToList();
        var rig = new Rig(stallAt: 3, stallMs: 40);
        var result = rig.Run(actions);
        Assert.Equal(0, result.Stalls);
        Assert.Equal(0, rig.SendTimes[4] - rig.SendTimes[3]); // 40 ms late: the next event is already due, t0 stays
        Assert.Equal(rig.Clock.Ms(10), rig.SendTimes[8] - rig.SendTimes[7]); // caught up by action 7, spacing back to 10 ms
    }

    [Fact]
    public void M1_002_Pause_moves_t0()
    {
        var s = new Scheduler(1000);
        s.Start(100);
        s.Pause(150);
        s.Pause(160); // a second pause call keeps the first moment
        s.Resume(450);
        Assert.Equal(400, s.T0);
        Assert.Equal(400 + 1000, s.Due(1_000_000));
    }

    [Fact]
    public void M1_002_Long_run_no_drift_fake_clock_8h()
    {
        // 1 s macro of 10 events, looped for 8 hours: every send time equals t0 + offset exactly.
        var actions = Enumerable.Range(0, 10).Select(i => Key((i * 100) + 100, i % 2 == 0)).ToList();
        var rig = new Rig();
        var t0 = rig.Clock.Now;
        var loops = 8 * 3600;
        var result = rig.Run(actions, new PlaybackOptions { Loops = loops, MaxDurationUs = 0 });

        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal(loops * 10, rig.SendTimes.Count);
        for (var i = 0; i < rig.SendTimes.Count; i++)
        {
            var offsetMs = ((i / 10) * 1000L) + ((i % 10) * 100) + 100;
            if (rig.SendTimes[i] != t0 + rig.Clock.Ms(offsetMs))
            {
                Assert.Fail($"drift at event {i}: {rig.SendTimes[i] - (t0 + rig.Clock.Ms(offsetMs))} ticks");
            }
        }
    }

    [Fact]
    public void M1_002_Time_limit_stops_playback()
    {
        var actions = new[] { Key(0, true), Key(1000, false) };
        var rig = new Rig();
        var result = rig.Run(actions, new PlaybackOptions { Loops = 0, MaxDurationUs = 5_000_000 });
        Assert.Equal(PlaybackOutcome.LimitReached, result.Outcome);
        Assert.True(rig.Sink.NothingHeld);
    }
}
