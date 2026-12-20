using ReTasked.Core.Bar;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Bar;

public class BarPlacementTests
{
    private static readonly PixelRect Screen = new(0, 0, 2560, 1440);

    [Theory]
    [InlineData(0, 1392, 2560, 48, 0, 0, 2560, 1392)] // bottom
    [InlineData(0, 0, 2560, 48, 0, 48, 2560, 1392)] // top
    [InlineData(0, 0, 48, 1440, 48, 0, 2512, 1440)] // left
    [InlineData(2512, 0, 48, 1440, 0, 0, 2512, 1440)] // right
    public void M1_020_Usable_area_cuts_an_overlapping_taskbar_on_any_side(int tx, int ty, int tw, int th, int ex, int ey, int ew, int eh)
    {
        // An auto-hide taskbar leaves the work area equal to the monitor: the band is cut off so the bar never sits under it.
        Assert.Equal(new PixelRect(ex, ey, ew, eh), BarPlacement.UsableArea(Screen, new PixelRect(tx, ty, tw, th)));
    }

    [Fact]
    public void M1_020_Usable_area_ignores_a_taskbar_on_another_monitor()
    {
        Assert.Equal(Screen, BarPlacement.UsableArea(Screen, new PixelRect(2560, 1392, 1920, 48)));
        Assert.Equal(Screen, BarPlacement.UsableArea(Screen, null));
    }

    [Fact]
    public void M1_020_Snap_aligns_to_near_edges_and_clamps_inside()
    {
        var area = new PixelRect(0, 48, 2560, 1392); // taskbar at the top
        Assert.Equal(new PixelRect(0, 48, 400, 40), BarPlacement.Snap(new PixelRect(10, 60, 400, 40), area, 16));
        Assert.Equal(new PixelRect(2160, 1400, 400, 40), BarPlacement.Snap(new PixelRect(2150, 1395, 400, 40), area, 16));
        Assert.Equal(new PixelRect(500, 500, 400, 40), BarPlacement.Snap(new PixelRect(500, 500, 400, 40), area, 16));
        Assert.Equal(new PixelRect(0, 48, 400, 40), BarPlacement.Snap(new PixelRect(-300, -10, 400, 40), area, 16));
    }

    [Fact]
    public void M1_020_Hide_edge_only_where_no_neighbouring_monitor()
    {
        var left = new PixelRect(0, 0, 1920, 1080);
        var right = new PixelRect(1920, 0, 2560, 1440);
        var areas = new[] { left, right };
        Assert.Equal(BarEdge.Top, BarPlacement.HideEdge(new PixelRect(100, 0, 400, 40), left, areas));
        Assert.Equal(BarEdge.Left, BarPlacement.HideEdge(new PixelRect(0, 500, 400, 40), left, areas));
        Assert.Equal(BarEdge.None, BarPlacement.HideEdge(new PixelRect(1520, 500, 400, 40), left, areas)); // the right monitor is there
        Assert.Equal(BarEdge.Right, BarPlacement.HideEdge(new PixelRect(4080, 500, 400, 40), right, areas));
        Assert.Equal(BarEdge.None, BarPlacement.HideEdge(new PixelRect(500, 500, 400, 40), left, areas));
    }

    [Fact]
    public void M2_033_The_bar_never_hides_over_a_taskbar_or_into_a_neighbouring_screen()
    {
        // Two monitors, each with its own taskbar at the bottom; the primary one is the only one Windows reports by position.
        var left = new PixelRect(0, 0, 1920, 1080);
        var right = new PixelRect(1920, 0, 1920, 1440);
        PixelRect[] monitors = [left, right];
        var leftWork = new PixelRect(0, 0, 1920, 1032);
        var rightWork = new PixelRect(1920, 0, 1920, 1392);
        PixelRect[] work = [leftWork, rightWork];
        var primaryTaskbar = new PixelRect(0, 1032, 1920, 48);

        // At the bottom of the second monitor's work area: its taskbar is below, not the screen edge.
        Assert.Equal(BarEdge.None, BarPlacement.HideEdge(new PixelRect(2500, 1352, 400, 40), rightWork, work, monitors, primaryTaskbar));
        // At the left edge of the right monitor, below the left monitor's work area but beside its taskbar.
        Assert.Equal(BarEdge.None, BarPlacement.HideEdge(new PixelRect(1920, 1036, 400, 40), rightWork, work, monitors, primaryTaskbar));
        // A real outer edge still hides.
        Assert.Equal(BarEdge.Top, BarPlacement.HideEdge(new PixelRect(2500, 0, 400, 40), rightWork, work, monitors, primaryTaskbar));
        Assert.Equal(BarEdge.Bottom, BarPlacement.HideEdge(new PixelRect(2500, 1352, 400, 40), rightWork, work, [left, right with { Height = 1392 }], null));
    }

    [Fact]
    public void M1_021_Hidden_rect_leaves_a_peek_strip_at_the_edge()
    {
        var bar = new PixelRect(100, 0, 400, 40);
        Assert.Equal(new PixelRect(100, -36, 400, 40), BarPlacement.Hidden(bar, Screen, BarEdge.Top, 4));
        Assert.Equal(new PixelRect(100, 1436, 400, 40), BarPlacement.Hidden(bar with { Y = 1400 }, Screen, BarEdge.Bottom, 4));
        Assert.Equal(new PixelRect(-396, 500, 400, 40), BarPlacement.Hidden(new PixelRect(0, 500, 400, 40), Screen, BarEdge.Left, 4));
        Assert.Equal(new PixelRect(2556, 500, 400, 40), BarPlacement.Hidden(new PixelRect(2160, 500, 400, 40), Screen, BarEdge.Right, 4));
        Assert.Equal(bar, BarPlacement.Hidden(bar, Screen, BarEdge.None, 4));
    }

    [Fact]
    public void M1_020_Move_bar_to_spots()
    {
        var area = new PixelRect(-1920, 0, 1920, 1032);
        Assert.Equal(new PixelRect(-1920, 0, 400, 40), BarPlacement.At(BarSpot.TopLeft, 400, 40, area));
        Assert.Equal(new PixelRect(-1160, 0, 400, 40), BarPlacement.At(BarSpot.TopCenter, 400, 40, area));
        Assert.Equal(new PixelRect(-400, 0, 400, 40), BarPlacement.At(BarSpot.TopRight, 400, 40, area));
        Assert.Equal(new PixelRect(-1920, 992, 400, 40), BarPlacement.At(BarSpot.BottomLeft, 400, 40, area));
        Assert.Equal(new PixelRect(-1160, 992, 400, 40), BarPlacement.At(BarSpot.BottomCenter, 400, 40, area));
        Assert.Equal(new PixelRect(-400, 992, 400, 40), BarPlacement.At(BarSpot.BottomRight, 400, 40, area));
    }

    [Fact]
    public void M1_020_Unplugged_monitor_brings_the_bar_back_to_the_primary()
    {
        var primary = new PixelRect(0, 0, 1920, 1032);
        var bar = new PixelRect(3000, 700, 400, 40); // was on a monitor that is gone
        var back = BarPlacement.EnsureVisible(bar, [primary], primary);
        Assert.True(back.X >= 0 && back.Right <= 1920 && back.Y >= 0 && back.Bottom <= 1032);
        Assert.Equal(new PixelRect(1520, 700, 400, 40), back);

        // Partly off the edge of a monitor that still exists: clamped into it, not moved to the primary.
        var second = new PixelRect(1920, 0, 2560, 1392);
        Assert.Equal(new PixelRect(4080, 1352, 400, 40), BarPlacement.EnsureVisible(new PixelRect(4300, 1380, 400, 40), [primary, second], primary));
    }

    [Fact]
    public void M1_020_Layout_key_ignores_monitor_order()
    {
        var a = new MonitorInfo("\\\\.\\DISPLAY1", new PixelRect(0, 0, 2560, 1440), 96, true);
        var b = new MonitorInfo("\\\\.\\DISPLAY2", new PixelRect(2560, 0, 1920, 1080), 144, false);
        Assert.Equal(BarPlacement.LayoutKey([a, b]), BarPlacement.LayoutKey([b, a]));
        Assert.NotEqual(BarPlacement.LayoutKey([a, b]), BarPlacement.LayoutKey([a]));
        Assert.NotEqual(BarPlacement.LayoutKey([a]), BarPlacement.LayoutKey([a with { Dpi = 120 }]));
    }
}

public class BarIdleTests
{
    private static readonly BarIdleSettings Defaults = new();

    [Fact]
    public void M1_021_Awake_then_dims_then_hides_at_edge()
    {
        var idle = new BarIdle(Defaults, 0);
        Assert.Equal(BarLook.Awake, idle.Update(Defaults.DimAfterMs - 1, cursorInside: false, canHide: true).Look);
        var dim = idle.Update(Defaults.DimAfterMs, false, true);
        Assert.Equal(BarLook.Dimmed, dim.Look);
        Assert.True(dim.ClickThrough);
        var hidden = idle.Update(Defaults.HideAfterMs, false, true);
        Assert.Equal(BarLook.Hidden, hidden.Look);
        Assert.True(hidden.ClickThrough);
    }

    [Fact]
    public void M1_021_Not_at_an_edge_only_dims()
    {
        var idle = new BarIdle(Defaults, 0);
        Assert.Equal(BarLook.Dimmed, idle.Update(Defaults.HideAfterMs * 10, false, canHide: false).Look);
    }

    [Fact]
    public void M1_021_Cursor_wakes_and_restarts_the_idle_time()
    {
        var idle = new BarIdle(Defaults, 0);
        Assert.Equal(BarLook.Hidden, idle.Update(60_000, false, true).Look);
        var awake = idle.Update(60_066, cursorInside: true, canHide: true);
        Assert.Equal(BarLook.Awake, awake.Look);
        Assert.False(awake.ClickThrough);
        Assert.Equal(BarLook.Awake, idle.Update(60_066 + Defaults.DimAfterMs - 1, false, true).Look);
        Assert.Equal(BarLook.Dimmed, idle.Update(60_066 + Defaults.DimAfterMs, false, true).Look);
    }

    [Fact]
    public void M1_021_Activity_and_hold_keep_it_awake()
    {
        var idle = new BarIdle(Defaults, 0);
        idle.Activity(9_000);
        Assert.Equal(BarLook.Awake, idle.Update(9_000 + Defaults.DimAfterMs - 1, false, true).Look);
        Assert.Equal(BarLook.Awake, idle.Update(100_000, false, true, hold: true).Look); // keyboard mode or an open menu
        Assert.Equal(BarLook.Awake, idle.Update(100_000 + Defaults.DimAfterMs - 1, false, true).Look);
    }

    [Fact]
    public void M1_021_Switched_off_stays_awake()
    {
        var off = Defaults with { Dim = false, HideAtEdge = false };
        var idle = new BarIdle(off, 0);
        var v = idle.Update(3_600_000, false, true);
        Assert.Equal(BarLook.Awake, v.Look);
        Assert.False(v.ClickThrough);
        Assert.Equal((0, 0), (v.DriftX, v.DriftY));
    }

    [Fact]
    public void M1_021_Hide_without_dim_goes_straight_to_hidden()
    {
        var idle = new BarIdle(Defaults with { Dim = false }, 0);
        Assert.Equal(BarLook.Awake, idle.Update(Defaults.HideAfterMs - 1, false, true).Look);
        Assert.Equal(BarLook.Hidden, idle.Update(Defaults.HideAfterMs, false, true).Look);
    }

    [Fact]
    public void M1_021_Drift_while_dimmed_is_small_stepwise_and_not_an_animation()
    {
        var s = Defaults with { HideAtEdge = false };
        var idle = new BarIdle(s, 0);
        var seen = new HashSet<(int, int)>();
        for (long t = s.DimAfterMs; t < s.DimAfterMs + (s.DriftPeriodMs * 16); t += 1000)
        {
            var v = idle.Update(t, false, false);
            Assert.InRange(v.DriftX, 0, s.DriftPixels);
            Assert.InRange(v.DriftY, 0, s.DriftPixels);
            seen.Add((v.DriftX, v.DriftY));

            // The offset changes only at period boundaries: constant inside one period.
            var same = idle.Update(t - ((t - s.DimAfterMs) % s.DriftPeriodMs), false, false);
            Assert.Equal((v.DriftX, v.DriftY), (same.DriftX, same.DriftY));
        }

        Assert.True(seen.Count >= 4, "the bar visits several positions over time");
        Assert.Equal((0, 0), (idle.Update(10, true, false).DriftX, 0));
    }

    [Fact]
    public void M1_021_Changed_reports_only_real_changes()
    {
        var idle = new BarIdle(Defaults, 0);
        var a = idle.Update(1000, false, true);
        var b = idle.Update(2000, false, true);
        Assert.Equal(a, b); // value equality: the app redraws only on a change, so nothing animates endlessly
    }
}

public class AutoClickerTests
{
    private static readonly MonitorInfo Monitor = new("M", new PixelRect(0, 0, 1920, 1080), 96, true);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void M1_020_Autoclicker_burst_at_a_fixed_point(int clicks)
    {
        var (macro, loops) = AutoClicker.Build(new AutoClickOptions(new PixelPoint(100, 200), MouseButton.Left, clicks, 500, 7), Monitor);
        Assert.Equal(7, loops);
        var buttons = macro.Actions.OfType<MouseButtonAction>().ToList();
        Assert.Equal(clicks * 2, buttons.Count);
        Assert.All(buttons, b => Assert.Equal((100, 200), (b.Target.X, b.Target.Y)));
        Assert.Equal(buttons.Select(b => b.Down), Enumerable.Range(0, clicks * 2).Select(i => i % 2 == 0));
        Assert.Equal(500 * 1000, macro.Actions[^1].TimeUs); // the interval ends the burst, so loops repeat at that rate
        Assert.False(ActionTranslator.IsGameMode(macro.Actions));
        Assert.True(macro.Actions.Zip(macro.Actions.Skip(1)).All(p => p.First.TimeUs <= p.Second.TimeUs));
    }

    [Fact]
    public void M1_020_Autoclicker_at_cursor_clicks_where_the_cursor_is_and_unlimited_is_zero_loops()
    {
        var (macro, loops) = AutoClicker.Build(new AutoClickOptions(null, MouseButton.Right, 1, 100, 0), Monitor);
        Assert.Equal(0, loops);
        Assert.True(ActionTranslator.IsGameMode(macro.Actions)); // buttons press where the cursor is, no absolute move
        var events = new List<InputEvent>();
        var tr = new ActionTranslator(_ => throw new InvalidOperationException("no absolute move"), true);
        Span<InputEvent> buf = stackalloc InputEvent[4];
        foreach (var a in macro.Actions)
        {
            var n = tr.Translate(a, buf);
            for (var i = 0; i < n; i++)
            {
                events.Add(buf[i]);
            }
        }

        Assert.DoesNotContain(events, e => e.Kind == InputKind.MoveAbsolute);
        Assert.Equal(2, events.Count(e => e.Kind == InputKind.Button));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -5)]
    public void M1_020_Autoclicker_rejects_bad_options(int clicks, int intervalMs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoClicker.Build(new AutoClickOptions(null, MouseButton.Left, clicks, intervalMs, 1), Monitor));
    }
}

public class JitterTests
{
    [Fact]
    public void M1_020_Randomness_off_by_default_and_bounded_when_on()
    {
        Assert.Equal(0, new PlaybackOptions().JitterUs);
        var rng = new Random(5);
        for (var i = 0; i < 10_000; i++)
        {
            var j = PlaybackOptions.NextJitterUs(rng, 3000);
            Assert.InRange(j, -3000, 3000);
        }

        Assert.Equal(0, PlaybackOptions.NextJitterUs(rng, 0));
    }
}

public class OwnChordTests
{
    private const int VkLShift = 0xA0;
    private const int VkLControl = 0xA2;
    private const int VkF2 = 0x71;

    [Fact]
    public void M1_020_Bar_hotkey_chords_are_never_recorded_but_the_bare_key_is()
    {
        var f = new HookEventFilter(new InputSignature(0x1234_5678)) { OwnChords = new HashSet<Hotkey> { new(VkF2, HotkeyModifiers.Control | HotkeyModifiers.Shift) } };
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(1, VkF2, 0x3C, true)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(2, VkF2, 0x3C, false)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(3, VkLControl, 0x1D, true)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(4, VkLShift, 0x2A, true)));
        Assert.Equal(FilterVerdict.OwnHotkey, f.Classify(HookRecord.Key(5, VkF2, 0x3C, true)));
        Assert.Equal(FilterVerdict.OwnHotkey, f.Classify(HookRecord.Key(6, VkF2, 0x3C, false)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(7, VkLShift, 0x2A, false)));

        // Ctrl alone + F2 is not the chord.
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(8, VkF2, 0x3C, true)));
    }
}