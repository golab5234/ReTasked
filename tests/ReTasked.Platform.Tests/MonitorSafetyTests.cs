using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Safety;
using ReTasked.Platform.Safety;
using Xunit;

namespace ReTasked.Platform.Tests;

public sealed class MonitorSafetyTests
{
    private static readonly PixelRect[] Monitors = [new(0, 0, 1920, 1080)];

    [Fact]
    public void M2_031_A_macro_that_moves_into_a_corner_does_not_stop_itself_but_a_person_still_can()
    {
        var owner = new PlaybackCursor();
        (int X, int Y)? cursor = (0, 1079);
        using var poller = new SafetyPoller(cursor: () => cursor, keyDown: _ => false) { Monitors = Monitors, CursorOwnedByPlayback = owner.Owns };
        using var stop = new StopFlag();
        poller.Arm(stop);
        owner.Placed(new PixelPoint(0, 1079)); // the macro clicks the Start button
        poller.Tick();
        Assert.False(stop.IsSet);

        owner.HumanMoved(); // the person grabs the mouse and pushes it into the corner
        poller.Tick();
        Assert.True(stop.IsSet);
    }

    [Fact]
    public void M2_031_The_cursor_elsewhere_than_where_the_macro_put_it_is_a_person()
    {
        var owner = new PlaybackCursor();
        owner.Placed(new PixelPoint(500, 500));
        Assert.True(owner.Owns(500, 500));
        Assert.False(owner.Owns(0, 0));
        owner.Reset();
        Assert.False(owner.Owns(500, 500));
    }

    [Fact]
    public void M2_032_The_monitor_layout_is_read_again_during_playback()
    {
        var refreshed = 0;
        using var poller = new SafetyPoller(cursor: () => (500, 500), keyDown: _ => false) { Monitors = Monitors, RefreshLayout = () => refreshed++ };
        using var stop = new StopFlag();
        for (var i = 0; i < 100; i++)
        {
            poller.Tick();
        }

        Assert.Equal(0, refreshed); // not armed: nothing to refresh
        poller.Arm(stop);
        for (var i = 0; i < 100; i++)
        {
            poller.Tick();
        }

        Assert.InRange(refreshed, 2, 4); // about every half second (50 ticks of 10 ms)
    }
}
