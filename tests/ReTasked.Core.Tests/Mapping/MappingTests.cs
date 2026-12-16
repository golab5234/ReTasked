using FsCheck;
using FsCheck.Fluent;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using Xunit;

namespace ReTasked.Core.Tests.Mapping;

public class MappingTests
{
    private static MonitorInfo Mon(string id, int x, int y, int w, int h, int scalePercent = 100, bool primary = false) =>
        new(id, new PixelRect(x, y, w, h), 96 * scalePercent / 100, primary);

    private static PixelPoint Map(MonitorInfo recordedOn, int x, int y, params MonitorInfo[] current) =>
        CoordinateMapper.Map(MouseTarget.FromScreen(x, y, recordedOn), new MonitorLayout(current));

    [Fact]
    public void M1_013_Exhaustive_inverse()
    {
        // Each axis is mapped independently, so checking every pixel of every width (and, the same function, every height)
        // from 1920 to 11520 px with negative and positive origins covers every pixel of those rectangles.
        long checkedPixels = 0;
        for (var size = 1920; size <= 11520; size++)
        {
            var origin = (size % 3) switch { 0 => 0, 1 => -size / 2, _ => -(size - 1) };
            var vd = new PixelRect(origin, origin, size, size);
            for (var p = origin; p < origin + size; p++)
            {
                var (ax, ay) = AbsoluteMapper.ToSendInput(p, p, vd);
                if (ax is < 0 or > 65535 || ay is < 0 or > 65535)
                {
                    Assert.Fail($"absolute {ax} out of range for pixel {p} in size {size}");
                }

                var (bx, by) = AbsoluteMapper.FromSendInput(ax, ay, vd);
                if (bx != p || by != p)
                {
                    Assert.Fail($"pixel {p} -> {ax} -> {bx} (size {size}, origin {origin})");
                }

                checkedPixels++;
            }
        }

        Assert.Equal(64_518_720, checkedPixels); // sum of 1920..11520
    }

    [Theory]
    [InlineData(0, 1920, 0)]
    [InlineData(1919, 1920, 65502)]
    [InlineData(-1920, 3840, 0)]
    [InlineData(-1, 3840, 32751)]
    [InlineData(0, 3840, 32768)]
    public void M1_013_Formula_is_ceil_of_offset_times_65536_over_width(int x, int width, int expected)
    {
        var vd = new PixelRect(width == 3840 ? -1920 : 0, 0, width, 1080);
        Assert.Equal(expected, AbsoluteMapper.ToSendInput(x, 0, vd).Ax);
    }

    public static TheoryData<string, int, int, int, int> Matrix => new()
    {
        // recorded screen, point; expected point on the current screen (hand-computed: offset+0.5 scaled, floored)
        { "1920x1080@100 -> 2560x1440@100", 959, 539, 1279, 719 },
        { "2560x1440@100 -> 1920x1080@100", 1279, 719, 959, 539 },
        { "2560x1440@125 -> 2560x1440@100", 2559, 1439, 2559, 1439 },
        { "3840x2160@150 -> 2560x1440@100", 1920, 1080, 1280, 720 },
        { "3840x2160@150 -> 1920x1080@100", 3839, 2159, 1919, 1079 },
        { "1920x1080@100 -> 3840x2160@150", 0, 0, 1, 1 },
        { "2560x1440@100 -> 3840x2160@150", 100, 50, 150, 75 },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void M1_012_Matrix(string screens, int x, int y, int ex, int ey)
    {
        var parts = screens.Split(" -> ");
        var from = Parse("A", parts[0]);
        var to = Parse("A", parts[1]);
        Assert.Equal(new PixelPoint(ex, ey), Map(from, x, y, to));
    }

    private static MonitorInfo Parse(string id, string s)
    {
        var size = s.Split('@')[0].Split('x');
        return Mon(id, 0, 0, int.Parse(size[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(size[1], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(s.Split('@')[1], System.Globalization.CultureInfo.InvariantCulture), primary: true);
    }

    [Fact]
    public void M1_012_Two_monitors_with_different_DPI_and_a_negative_origin()
    {
        var primary = Mon("P", 0, 0, 2560, 1440, 100, primary: true);
        var left = Mon("L", -3840, -200, 3840, 2160, 150);
        Assert.Equal(new PixelPoint(-1, 1959), Map(left, -1, 1959, primary, left));
        Assert.Equal(new PixelPoint(-3840, -200), Map(left, -3840, -200, primary, left));
        Assert.Equal(new PixelPoint(2559, 0), Map(primary, 2559, 0, primary, left));

        // the left monitor is replaced by a 2560x1440 one at 125% that now touches the primary at y = 0
        var smallerLeft = Mon("L", -2560, 0, 2560, 1440, 125);
        Assert.Equal(new PixelPoint(-1, 1439), Map(left, -1, 1959, primary, smallerLeft));
        Assert.Equal(new PixelPoint(-1280, 720), Map(left, -1920, 880, primary, smallerLeft));
    }

    [Fact]
    public void M1_012_Missing_monitor_falls_back_to_primary()
    {
        var primary = Mon("P", 0, 0, 1920, 1080, 100, primary: true);
        var gone = Mon("GONE", -2560, 0, 2560, 1440, 125);
        Assert.Equal(new PixelPoint(960, 540), Map(gone, -1280, 720, primary));
        Assert.Equal(new PixelPoint(1919, 1079), Map(gone, -1, 1439, primary));
    }

    [Fact]
    public void M1_012_Primary_changed_keeps_relative_position()
    {
        var oldPrimary = Mon("A", 0, 0, 2560, 1440, 100, primary: true);
        var side = Mon("B", 2560, 0, 1920, 1080, 100);
        var point = new PixelPoint(2560 + 100, 200);

        // B becomes the primary monitor (origin 0,0) and A moves to its left
        var newB = Mon("B", 0, 0, 1920, 1080, 100, primary: true);
        var newA = Mon("A", -2560, 0, 2560, 1440, 100);
        Assert.Equal(new PixelPoint(100, 200), Map(side, point.X, point.Y, newA, newB));
        Assert.Equal(new PixelPoint(-2560 + 10, 20), Map(oldPrimary, 10, 20, newA, newB));
    }

    [Fact]
    public void M1_012_Scaling_100_to_300_percent_keeps_physical_pixels_on_the_same_mode()
    {
        foreach (var scale in new[] { 100, 125, 150, 175, 200, 225, 250, 300 })
        {
            var recorded = Mon("A", 0, 0, 3840, 2160, 100, primary: true);
            var now = Mon("A", 0, 0, 3840, 2160, scale, primary: true);
            Assert.Equal(new PixelPoint(1234, 567), Map(recorded, 1234, 567, now));
        }
    }

    [Fact]
    public void M1_012_Window_space_is_recomputed_from_the_current_client_rect()
    {
        var mon = Mon("A", 0, 0, 2560, 1440, 100, primary: true);
        var recordedClient = new PixelRect(100, 100, 800, 600);
        var target = CoordinateMapper.InClient(500, 400, mon, recordedClient);
        Assert.Equal(CoordSpace.Client, target.Space);

        var layout = new MonitorLayout([mon]);
        Assert.Equal(new PixelPoint(500, 400), CoordinateMapper.Map(target, layout, recordedClient));
        Assert.Equal(new PixelPoint(1400, 1100), CoordinateMapper.Map(target, layout, new PixelRect(1000, 800, 800, 600)));
        Assert.Equal(new PixelPoint(1801, 1401), CoordinateMapper.Map(target, layout, new PixelRect(1000, 800, 1600, 1200)));

        // without a window rectangle the screen position is used
        Assert.Equal(new PixelPoint(500, 400), CoordinateMapper.Map(target, layout));
    }

    [Fact]
    public void M1_012_Mapped_points_always_land_on_a_current_monitor()
    {
        var gen = from w1 in Gen.Choose(640, 7680)
                  from h1 in Gen.Choose(480, 4320)
                  from w2 in Gen.Choose(640, 7680)
                  from h2 in Gen.Choose(480, 4320)
                  from ox in Gen.Choose(-8000, 8000)
                  from oy in Gen.Choose(-4000, 4000)
                  from fx in Gen.Choose(0, 10_000)
                  from fy in Gen.Choose(0, 10_000)
                  from same in Gen.Elements(true, false)
                  select (w1, h1, w2, h2, ox, oy, fx, fy, same);
        Prop.ForAll(gen.ToArbitrary(), c =>
        {
            var recorded = Mon("R", c.ox, c.oy, c.w1, c.h1, 150);
            var x = c.ox + (int)((long)c.fx * (c.w1 - 1) / 10_000);
            var y = c.oy + (int)((long)c.fy * (c.h1 - 1) / 10_000);
            var primary = Mon("P", 0, 0, c.w2, c.h2, 100, primary: true);
            var layout = c.same ? new[] { primary, recorded } : [primary];
            var p = Map(recorded, x, y, layout);
            var expectedMonitor = c.same ? recorded : primary;
            return expectedMonitor.Bounds.Contains(p.X, p.Y) && (!c.same || p == new PixelPoint(x, y));
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(2000));
    }

    [Fact]
    public void M1_028_Lower_fullscreen_mode_uses_current_mode()
    {
        var desktop = Mon("A", 0, 0, 2560, 1440, 100, primary: true);
        var gameMode = Mon("A", 0, 0, 1280, 720, 100, primary: true); // a game switched the display to 1280x720
        Assert.Equal(new PixelPoint(639, 359), Map(desktop, 1279, 719, gameMode));
        Assert.Equal(new PixelPoint(1279, 719), Map(desktop, 2559, 1439, gameMode));

        var layout = new MonitorLayout([gameMode]);
        Assert.Equal(new PixelRect(0, 0, 1280, 720), layout.VirtualDesktop);
        var (ax, ay) = AbsoluteMapper.ToSendInput(1279, 719, layout.VirtualDesktop);
        Assert.Equal((1279, 719), AbsoluteMapper.FromSendInput(ax, ay, layout.VirtualDesktop));
    }

    [Fact]
    public void M1_012_Virtual_desktop_is_the_union_of_all_monitors()
    {
        var layout = new MonitorLayout([Mon("P", 0, 0, 2560, 1440, 100, true), Mon("L", -3840, -200, 3840, 2160, 150), Mon("T", 0, -1080, 1920, 1080)]);
        Assert.Equal(new PixelRect(-3840, -1080, 6400, 3040), layout.VirtualDesktop);
        Assert.Equal("P", layout.Primary.Id);
    }
}
