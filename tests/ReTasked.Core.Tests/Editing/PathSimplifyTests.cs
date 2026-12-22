using System.Diagnostics;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using Xunit;

namespace ReTasked.Core.Tests.Editing;

public sealed class PathSimplifyTests
{
    private static readonly MonitorInfo Main = new("A", new PixelRect(0, 0, 2560, 1440), 96, true);
    private static readonly MonitorInfo Left = new("B", new PixelRect(-1920, 0, 1920, 1080), 144, false);

    private static MouseMoveAction Move(long ms, int x, int y, MonitorInfo? m = null) => new(ms * 1000, MouseTarget.FromScreen(x, y, m ?? Main));

    private static MouseButtonAction Button(long ms, bool down, int x, int y) => new(ms * 1000, MouseButton.Left, down, MouseTarget.FromScreen(x, y, Main));

    private static MacroEditor Edit(params MacroAction[] actions)
    {
        var m = new Macro();
        m.Actions.AddRange(actions);
        return new MacroEditor(m);
    }

    /// <summary>A straight line with one pixel of noise, 8 ms per point.</summary>
    private static IEnumerable<MacroAction> Line(int points, long startMs = 0, int y = 100) =>
        Enumerable.Range(0, points).Select(i => Move(startMs + (i * 8), i * 5, y + (i % 2)));

    private static List<(long, int, int)> Points(MacroEditor e) =>
        [.. e.Actions.Select(a => (a.TimeUs / 1000, WindowMapper.TargetOf(a)?.X ?? -1, WindowMapper.TargetOf(a)?.Y ?? -1))];

    [Fact]
    public void M2_059_A_nearly_straight_line_keeps_its_ends_and_their_times()
    {
        var e = Edit([.. Line(50)]);
        Assert.Equal(2, e.CountAfterSimplify(null, 2));
        Assert.Equal(50, e.Actions.Count); // counting changes nothing
        Assert.False(e.CanUndo);
        Assert.True(e.Simplify(null, 2));
        Assert.Equal([(0, 0, 100), (392, 245, 101)], Points(e));
    }

    [Fact]
    public void M2_059_A_corner_stays_and_zero_tolerance_removes_only_points_on_the_line()
    {
        MacroAction[] path = [Move(0, 0, 0), Move(8, 50, 0), Move(16, 100, 0), Move(24, 100, 50), Move(32, 100, 100), Move(40, 101, 101)];
        var e = Edit(path);
        Assert.True(e.Simplify(null, 0));
        Assert.Equal([(0, 0, 0), (16, 100, 0), (32, 100, 100), (40, 101, 101)], Points(e));
    }

    [Fact]
    public void M2_059_A_path_that_returns_to_its_start_keeps_its_far_point()
    {
        var e = Edit(Move(0, 0, 0), Move(8, 200, 0), Move(16, 0, 0));
        Assert.Equal(3, e.CountAfterSimplify(null, 5));
        e = Edit(Move(0, 0, 0), Move(8, 100, 0), Move(16, 300, 0), Move(24, 50, 0)); // beyond the end of the segment, still on its line
        Assert.Contains((16, 300, 0), Points(Simplified(e, 5)));
    }

    private static MacroEditor Simplified(MacroEditor e, int tolerance)
    {
        Assert.True(e.Simplify(null, tolerance));
        return e;
    }

    [Fact]
    public void M2_059_Drags_clicks_keys_wheel_waits_and_texts_stay_with_their_times()
    {
        MacroAction[] others =
        [
            Button(100, true, 50, 100), Move(108, 60, 100), Move(116, 70, 100), Move(124, 80, 100), Button(132, false, 80, 100),
            new KeyAction(140, 0x41, 0x1E, false, true), new KeyAction(150, 0x41, 0x1E, false, false), new WheelAction(160_000, 120, false),
            new TypeTextAction(170_000, "x"), new PixelWaitAction(180_000, 5, 5, Main, 0, 5, 1000, PixelTimeoutAction.Stop, false),
        ];
        for (var i = 5; i < 7; i++)
        {
            others[i] = others[i].AtTime(others[i].TimeUs * 1000, null);
        }

        var e = Simplified(Edit([.. Line(10), .. others, .. Line(10, 200)]), 2);
        Assert.Equal(others.Length + 4, e.Actions.Count);
        Assert.Equal(others.Select(a => (a.GetType(), a.TimeUs)), e.Actions.Skip(2).Take(others.Length).Select(a => (a.GetType(), a.TimeUs)));
        Assert.Equal((72L, 45), (Points(e)[1].Item1, Points(e)[1].Item2)); // the place before the click
    }

    [Fact]
    public void M2_059_A_place_where_the_cursor_rests_stays()
    {
        var e = Simplified(Edit([.. Line(10), .. Line(10, 72 + 100).Select(a => Move(a.TimeUs / 1000, WindowMapper.TargetOf(a)!.X + 45, 100))]), 2);
        Assert.Equal([0, 72, 172, 244], Points(e).Select(p => p.Item1));
    }

    [Fact]
    public void M2_059_Only_the_selection_changes_and_one_undo_restores_everything()
    {
        MacroAction[] all = [.. Line(10), Button(100, true, 0, 0), .. Line(10, 108), Button(200, false, 0, 0), .. Line(10, 208)];
        var e = Edit(all);
        var before = Points(e);
        // Selected: the last three moves before the press, the whole drag and the last line.
        var rows = Enumerable.Range(7, 25).ToArray();
        Assert.True(e.Simplify(rows, 2));
        Assert.Equal(all.Length - 1 - 8, e.Actions.Count);
        Assert.Equal(before[..8], Points(e)[..8]);
        Assert.True(e.Undo());
        Assert.Equal(before, Points(e));
        Assert.False(e.CanUndo);
        Assert.True(e.Redo());
        Assert.Equal(all.Length - 9, e.Actions.Count);
    }

    [Fact]
    public void M2_059_Nothing_to_remove_makes_no_undo_step()
    {
        var e = Edit(Move(0, 0, 0), Move(8, 100, 100));
        Assert.True(e.Simplify(null, 100));
        Assert.False(e.CanUndo);
    }

    [Fact]
    public void M2_059_Monitors_and_windows_are_never_joined()
    {
        var w1 = new WindowRef("One", "C", "a.exe", 800, 600, 96);
        var w2 = w1 with { Title = "Two" };
        MouseMoveAction In(long ms, int x, WindowRef w) => new(ms * 1000, MouseTarget.ForWindow(new WindowPoint(w, x, 0)));
        MacroAction[] path =
        [
            Move(0, -20, 0, Left), Move(8, -10, 0, Left), Move(16, 0, 0), Move(24, 10, 0), Move(32, 20, 0),
            In(40, 30, w1), In(48, 40, w1), In(56, 50, w1), In(64, 60, w2), In(72, 70, w2), In(80, 80, w2),
        ];
        Assert.Equal([0, 8, 16, 32, 40, 56, 64, 80], Points(Simplified(Edit(path), 3)).Select(p => p.Item1));
    }

    [Fact]
    public void M2_059_Game_mode_and_read_only_macros_are_refused()
    {
        var game = Edit(new MouseDeltaAction(0, 1, 1), new MouseDeltaAction(8000, 1, 1), new MouseDeltaAction(16000, 1, 1));
        Assert.False(game.CanSimplify);
        Assert.False(game.Simplify(null, 5));
        Assert.Equal(3, game.CountAfterSimplify(null, 5));
        var readOnly = Edit([.. Line(5), new UnknownAction(50_000, "new", [], false)]);
        Assert.False(readOnly.CanSimplify);
        Assert.False(readOnly.Simplify(null, 5));
        Assert.Equal(6, readOnly.CountAfterSimplify(null, 5));
        Assert.False(Edit([.. Line(5)]).Simplify(null, -1));
        Assert.False(Edit([.. Line(5)]).Simplify(null, MacroEditor.MaxTolerance + 1));
    }

    [Fact]
    public void M2_059_Every_removed_point_is_within_the_tolerance_of_the_new_path()
    {
        var random = new Random(7);
        int x = 500, y = 500;
        var path = Enumerable.Range(0, 3000).Select(i => Move(i * 4, x += random.Next(-9, 14), y += random.Next(-9, 10))).ToArray<MacroAction>();
        var e = Simplified(Edit(path), 6);
        Assert.InRange(e.Actions.Count, 2, 1500);
        var kept = Points(e);
        var k = 0;
        foreach (var a in path)
        {
            while (k + 2 < kept.Count && kept[k + 1].Item1 * 1000 < a.TimeUs)
            {
                k++;
            }

            var p = WindowMapper.TargetOf(a)!;
            Assert.InRange(Distance(p.X, p.Y, kept[k], kept[k + 1]), 0, 6.0001);
        }
    }

    private static double Distance(double x, double y, (long T, int X, int Y) a, (long T, int X, int Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = (dx * dx) + (dy * dy);
        var t = length == 0 ? 0 : Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / length, 0, 1);
        return Math.Sqrt(Math.Pow(x - a.X - (t * dx), 2) + Math.Pow(y - a.Y - (t * dy), 2));
    }

    [Fact]
    public void M2_059_A_very_long_and_unfriendly_path_is_counted_quickly()
    {
        // A zigzag that keeps growing splits off one point at a time: the worst case of the algorithm.
        var path = Enumerable.Range(0, 400_000).Select(i => Move(i, i % 2560, 700 + (i % 2 == 0 ? i % 700 : -(i % 700)))).ToArray<MacroAction>();
        var e = Edit(path);
        var watch = Stopwatch.StartNew();
        Assert.InRange(e.CountAfterSimplify(null, 1), 2, path.Length);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
    }
}
