using ReTasked.Platform.Monitors;
using ReTasked.Platform.Screen;
using Xunit;

namespace ReTasked.Platform.Tests;

public sealed class ScreenPixelTests
{
    [Fact]
    public void M2_047_A_point_off_every_monitor_is_a_failed_read_and_a_real_point_reads()
    {
        var pixels = new GdiPixelSource();
        var layout = Win32MonitorSource.Current();
        var desk = layout.VirtualDesktop;
        Assert.False(pixels.TryRead(desk.X - 50_000, desk.Y - 50_000, out _));
        var p = layout.Primary.Bounds;
        Assert.True(pixels.TryRead(p.X + (p.Width / 2), p.Y + (p.Height / 2), out var rgb));
        Assert.InRange(rgb, 0, 0xFFFFFF);
    }

    [Fact]
    public void M2_047_HDR_state_is_unknown_for_a_monitor_that_does_not_exist()
    {
        Assert.Null(HdrProbe.IsOn(@"\\.\DISPLAY_NOT_THERE"));
        var primary = Win32MonitorSource.Current().Primary.Id;
        _ = HdrProbe.IsOn(primary); // must not throw; a build machine without a real display may answer null (non-null on the reference PC, 2026-12-21)
    }
}
