using System.Diagnostics;
using System.Text.Json.Nodes;
using FsCheck;
using FsCheck.Fluent;
using ReTasked.Core.Model;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;
using Kind = ReTasked.Core.Model.MacroEditor.PressKind;

namespace ReTasked.Core.Tests.Editing;

public sealed class EditorStepsTests
{
    private const int A = 0x41;
    private const int B = 0x42;
    private const int Ctrl = 0xA2;

    private static readonly WindowRef Notes = new("Notes", "NotesClass", "notes.exe", 800, 600, 96);
    private static readonly WindowRef Paint = new("Paint", "PaintClass", "paint.exe", 800, 600, 96);

    private static MouseTarget At(int x) => MouseTarget.FromScreen(x, 10, Primary);

    private static MouseTarget In(WindowRef window, int x) => MouseTarget.ForWindow(new WindowPoint(window, x, 10));

    private static KeyAction Key(long ms, int vk, bool down) => new(ms * 1000, vk, 30, false, down);

    private static MouseButtonAction Button(long ms, bool down, int x = 5, MouseButton button = MouseButton.Left) => new(ms * 1000, button, down, At(x));

    private static MouseMoveAction Move(long ms, int x = 1) => new(ms * 1000, At(x));

    private static MouseMoveAction Move(long ms, MouseTarget target) => new(ms * 1000, target);

    private static WheelAction Wheel(long ms) => new(ms * 1000, 120, false);

    private static MacroEditor Edit(params MacroAction[] actions)
    {
        var m = new Macro();
        m.Actions.AddRange(actions);
        return new MacroEditor(m);
    }

    private static List<(int, int)> View(MacroEditor e) => [.. e.View.Select(v => (v.Row, v.Count))];

    private static string Text(MacroAction a) => a switch
    {
        KeyAction k => (k.Down ? "+" : "-") + (k.Vk switch { A => "A", B => "B", Ctrl => "Ctrl", _ => "k" + k.Vk }) + (k.ScanCode == 30 ? "" : "/" + k.ScanCode) + (k.Extended ? "e" : ""),
        MouseButtonAction b => (b.Down ? "+" : "-") + b.Button,
        MouseMoveAction or MouseDeltaAction => "move",
        _ => "wheel",
    };

    private static string Text(MacroEditor e) => string.Join(" ", e.Actions.Select(Text));

    private static long[] Gaps(MacroEditor e, int from) => [.. Enumerable.Range(from, e.Actions.Count - from).Select(i => (e.Actions[i].TimeUs - e.Actions[i - 1].TimeUs) / 1000)];

    /// <summary>What is down after the first <paramref name="count"/> actions, replayed from an empty state.</summary>
    private static HashSet<object> Held(IReadOnlyList<MacroAction> actions, int count = int.MaxValue)
    {
        var held = new HashSet<object>();
        foreach (var a in actions.Take(count))
        {
            object? id = a switch
            {
                KeyAction k => (k.Vk, k.ScanCode, k.Extended),
                MouseButtonAction b => b.Button,
                _ => null,
            };
            var down = a is KeyAction { Down: true } or MouseButtonAction { Down: true };
            if (id is not null && down) { held.Add(id); }
            else if (id is not null) { held.Remove(id); }
        }

        return held;
    }

    private static List<(MacroAction Action, long TimeUs)> Snapshot(MacroEditor e) =>
        [.. e.Actions.Select((a, i) => (e.Identity(i), a.TimeUs))];

    /// <summary>The operation works, leaves nothing held and is exactly one undo step.</summary>
    private static void Does(MacroEditor e, Func<bool> operation)
    {
        Assert.False(e.CanUndo);
        var before = Snapshot(e);
        Assert.True(operation());
        Assert.Empty(Held(e.Actions));
        var after = Snapshot(e);
        Assert.True(e.Undo());
        Assert.Equal(before, Snapshot(e));
        Assert.False(e.CanUndo);
        Assert.True(e.Redo());
        Assert.Equal(after, Snapshot(e));
        Assert.False(e.CanRedo);
    }

    private static void Refuses(MacroEditor e, Func<bool> operation)
    {
        Assert.False(e.CanUndo);
        var before = Snapshot(e);
        Assert.False(operation());
        Assert.Equal(before, Snapshot(e));
        Assert.False(e.CanUndo);
    }

    [Fact]
    public void M2_062_Neighbouring_moves_are_one_step_until_a_rest_of_100_ms()
    {
        var e = Edit(Move(0), Move(99), Move(198), Move(298), Move(300), Wheel(301), Move(302));
        Assert.Equal([(0, 3), (3, 2), (5, 1), (6, 1)], View(e));
    }

    [Fact]
    public void M2_062_Relative_moves_are_joined_too()
    {
        var e = Edit(new MouseDeltaAction(0, 1, 0), new MouseDeltaAction(8_000, 1, 0), new MouseDeltaAction(107_999, 1, 0), new MouseDeltaAction(207_999, 1, 0));
        Assert.Equal([(0, 3), (3, 1)], View(e));
    }

    [Fact]
    public void M2_062_Another_kind_of_place_begins_a_new_step()
    {
        var client = new MouseTarget(1, 1, Primary, 0.5, 0.5, CoordSpace.Client, 0.1, 0.1);
        var e = Edit(Move(0), Move(1), Move(2, In(Notes, 1)), Move(3, In(Notes, 2)), Move(4, In(Paint, 2)), Move(5, client), Move(6, client with { Space = CoordSpace.Window }), Move(7));
        Assert.Equal([(0, 2), (2, 2), (4, 1), (5, 1), (6, 1), (7, 1)], View(e));
    }

    [Fact]
    public void M2_062_View_counts_rows_and_not_actions()
    {
        // The tap is one row with two actions, so every row after it differs from its action index.
        var e = Edit(Move(0), Move(1), Key(2, A, true), Key(3, A, false), Move(4), Move(5), Key(6, B, true), Move(7), Move(8), Key(9, B, false));
        Assert.Equal([(0, 2), (2, 1), (3, 2), (5, 1), (6, 2), (8, 1)], View(e));
    }

    [Fact]
    public void M2_062_A_move_inserted_apart_stays_a_step_of_its_own()
    {
        var e = Edit(Move(0), Move(1), Move(2), Move(3));
        Assert.True(e.Insert(2, Move(0), 1000, apart: true));
        Assert.Equal([(0, 2), (2, 1), (3, 2)], View(e));
        Assert.True(e.Undo());
        Assert.Equal([(0, 4)], View(e));
        Assert.True(e.Insert(2, Move(0), 1000));
        Assert.Equal([(0, 5)], View(e));
    }

    [Fact]
    public void M2_062_An_empty_macro_has_no_steps()
    {
        Assert.Empty(Edit().View);
    }

    [Fact]
    public void M2_062_Opening_and_saving_without_an_edit_changes_nothing()
    {
        var m = SampleMacro();
        m.Extra["future"] = 42;
        m.Actions.AddRange([
            Move(50), Move(58), Move(300), Move(301, In(Notes, 3)), Move(302, In(Paint, 3)),
            Key(303, A, true), Key(304, A, true), new KeyAction(305_000, A, 30, false, false) { Extra = new() { ["future"] = true } },
            Button(306, true, 1), Button(307, false, 9), Key(308, B, false), Key(309, Ctrl, true),
        ]);
        var file = Write(m);
        var source = Read(file);
        var e = new MacroEditor(source);
        Assert.NotEmpty(e.View);
        var built = e.Build().Actions;
        Assert.Equal(source.Actions.Count, built.Count);
        Assert.All(built, (a, i) => Assert.Same(source.Actions[i], a));
        Assert.Equal(file, Write(e.Build()));
        // An edit that is undone leaves no trace either.
        Assert.True(e.DeleteRows([1, 3]));
        Assert.NotEqual(file, Write(e.Build()));
        Assert.True(e.Undo());
        Assert.Equal(file, Write(e.Build()));
    }

    [Fact]
    public void M2_062_Identity_survives_edits_of_other_actions()
    {
        MacroAction move = Move(20), wheel = Wheel(30);
        var e = Edit(Key(0, A, true), Key(10, A, false), move, wheel);
        Assert.True(e.InsertPress(0, Key(0, B, true), 5000));
        Assert.Same(move, e.Identity(4));
        Assert.True(e.DeleteRows([1]));
        Assert.Same(move, e.Identity(2));
        Assert.True(e.SetDelays([1, 2], 77_000));
        Assert.Same(move, e.Identity(2));
        Assert.Same(wheel, e.Identity(3));
        Assert.NotEqual(move.TimeUs, e.Actions[2].TimeUs);
    }

    [Fact]
    public void M2_062_A_hundred_thousand_moves_are_one_step()
    {
        var e = Edit([.. Enumerable.Range(0, 100_000).Select(i => Move(i, i % 2560))]);
        Timed("view of 100000 moves", () => Assert.Equal([(0, 100_000)], View(e)));
    }

    [Fact]
    public void M2_062_Every_edit_of_a_hundred_thousand_events_shows_quickly()
    {
        var e = Edit([.. Enumerable.Range(0, 100_000).Select(i => (i % 10) switch
        {
            5 => (MacroAction)Key(i, A, true),
            6 => Key(i, A, false),
            7 => Button(i, true),
            9 => Button(i, false),
            _ => Move(i, i % 2560),
        })]);
        Timed("first view", () => Assert.Equal(50_000, e.View.Count)); // moves, tap, press, move, release per ten events
        Timed("insert", () => { Assert.True(e.InsertPress(50_000, Key(0, B, true), 1000)); _ = e.View; });
        Timed("change", () => { Assert.True(e.Change(50_009, Button(0, true, 3, MouseButton.Right), 1000)); _ = e.View; });
        var tap = e.Rows.Select((r, i) => (r, i)).Last(x => x.r.Paired).i;
        Timed("set press", () => { Assert.True(e.SetPress(tap, Kind.Down)); _ = e.View; });
        Timed("delete", () => { Assert.True(e.DeleteRows(Enumerable.Range(1000, 40_000))); _ = e.View; });
        Timed("undo", () => { Assert.True(e.Undo()); _ = e.View; });
        Assert.Empty(Held(e.Actions));
    }

    private static void Timed(string what, Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {watch.ElapsedMilliseconds} ms");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
    }

    [Fact]
    public void M2_063_An_inserted_press_is_one_tap_with_a_hold_of_80_ms()
    {
        foreach (var press in new MacroAction[] { Key(0, A, true), Button(0, true) })
        {
            var e = Edit(Wheel(10), Wheel(20));
            Does(e, () => e.InsertPress(1, press, 5000));
            Assert.Equal([10_000L, 15_000, 95_000, 105_000], e.Actions.Select(a => a.TimeUs));
            Assert.Equal(3, e.Rows.Count);
            Assert.Equal(Kind.Tap, e.Press(1));
            Assert.Null(e.Press(0));
        }
    }

    [Fact]
    public void M2_063_A_tap_becomes_a_hold_around_another_action_and_a_tap_again()
    {
        foreach (var (down, up) in new (MacroAction, MacroAction)[] { (Key(10, A, true), Key(60, A, false)), (Button(10, true), Button(60, false)) })
        {
            var e = Edit(down, up, Wheel(100));
            Does(e, () => e.SetPress(0, Kind.Down));
            Assert.Equal([Kind.Down, Kind.Up, null], e.Rows.Select((_, i) => e.Press(i)));
            Assert.Equal([10_000L, 60_000, 100_000], e.Actions.Select(a => a.TimeUs)); // only shown in another way
            Assert.True(e.Insert(1, Wheel(0), 7000));
            Assert.Equal(4, e.Rows.Count);
            Assert.True(e.CanTap(0));
            Assert.True(e.SetPress(0, Kind.Tap));
            Assert.Equal([Kind.Tap, null, null], e.Rows.Select((_, i) => e.Press(i)));
            Assert.Empty(Held(e.Actions));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void M2_063_Joining_an_untouched_hold_gives_the_same_times_back(int row)
    {
        var e = Edit(Key(10, A, true), Key(60, A, false), Wheel(100));
        Assert.True(e.SetPress(0, Kind.Down));
        Assert.True(e.CanTap(row));
        Assert.True(e.SetPress(row, Kind.Tap));
        Assert.Equal(Kind.Tap, e.Press(0));
        Assert.Equal([10_000L, 60_000, 100_000], e.Actions.Select(a => a.TimeUs));
    }

    [Fact]
    public void M2_063_Joining_a_hold_keeps_the_order_and_the_pauses_of_the_others()
    {
        var e = Edit(Key(10, A, true), Move(20), Wheel(35), Key(50, A, false), Key(70, B, true), Key(90, B, false));
        Does(e, () => e.SetPress(0, Kind.Tap));
        Assert.Equal("+A -A move wheel +B -B", Text(e));
        Assert.Equal([15L, 35, 20], Gaps(e, 3));
    }

    [Fact]
    public void M2_063_A_tap_becomes_a_release_only()
    {
        foreach (var (down, up) in new (MacroAction, MacroAction)[] { (Key(10, A, true), Key(60, A, false)), (Button(10, true), Button(60, false)) })
        {
            var e = Edit(down, up, Wheel(100));
            Does(e, () => e.SetPress(0, Kind.Up));
            Assert.Equal([Kind.Up, null], e.Rows.Select((_, i) => e.Press(i)));
            Assert.Equal(40, Gaps(e, 1)[0]);
        }
    }

    [Fact]
    public void M2_063_A_release_becomes_a_press_with_its_own_release()
    {
        foreach (var up in new MacroAction[] { Key(10, A, false), Button(10, false) })
        {
            var e = Edit(up, Wheel(20));
            Does(e, () => e.SetPress(0, Kind.Down));
            Assert.Equal([Kind.Down, Kind.Up, null], e.Rows.Select((_, i) => e.Press(i)));
            Assert.Equal(10, Gaps(e, 1)[1]);
            Assert.True(e.Undo());
            Assert.True(e.SetPress(0, Kind.Tap));
            Assert.Equal([Kind.Tap, null], e.Rows.Select((_, i) => e.Press(i)));
        }
    }

    [Fact]
    public void M2_063_A_press_inside_another_hold_cannot_be_a_tap()
    {
        var e = Edit(Key(0, Ctrl, true), Key(10, A, true), Key(20, A, false), Key(30, Ctrl, false));
        Assert.False(e.CanTap(1));
        Assert.False(e.CanTap(2));
        Refuses(e, () => e.SetPress(1, Kind.Tap));
        Refuses(e, () => e.SetPress(2, Kind.Tap));
        Assert.True(e.CanTap(0));
        Does(e, () => e.SetPress(0, Kind.Tap));
        Assert.Equal("+Ctrl -Ctrl +A -A", Text(e));
    }

    [Fact]
    public void M2_063_Joining_a_repeated_press_does_not_hold_the_key_during_the_rest()
    {
        // Auto-repeat is one hold: what ran after the release of the key must not run with the key down afterwards.
        var e = Edit(Key(0, A, true), Key(500, A, true), Key(530, A, false), Key(1000, B, true), Key(1050, B, false), Wheel(2000));
        Assert.True(e.CanTap(0));
        Does(e, () => e.SetPress(0, Kind.Tap));
        Assert.Equal(Kind.Tap, e.Press(0));
        var b = e.Actions.ToList().FindIndex(a => a is KeyAction { Vk: B, Down: true });
        Assert.True(Held(e.Actions, b).Count == 0, "still held before +B: " + Text(e));
    }

    [Fact]
    public void M2_063_Setting_the_kind_a_row_already_has_is_not_an_edit()
    {
        var e = Edit(Key(0, A, true), Key(10, A, false), Key(20, B, false));
        var before = Snapshot(e);
        Assert.True(e.SetPress(0, Kind.Tap));
        Assert.True(e.SetPress(1, Kind.Up));
        Assert.Equal(before, Snapshot(e));
        Assert.False(e.CanUndo); // an undo step without a visible change would only confuse
    }

    [Fact]
    public void M2_063_Rows_without_a_key_or_button_have_no_press_kind()
    {
        var e = Edit(Move(0), Wheel(1), new MouseMoveAction(2000, In(Notes, 1)));
        for (var row = 0; row < 3; row++)
        {
            Assert.Null(e.Press(row));
            Assert.False(e.CanTap(row));
            Refuses(e, () => e.SetPress(row, Kind.Tap));
            Refuses(e, () => e.SetPress(row, Kind.Down));
        }
    }

    [Fact]
    public void M2_063_Unknown_actions_make_every_change_impossible()
    {
        var e = Edit(Key(0, A, true), Key(10, A, false), Key(20, B, true), new UnknownAction(30_000, "future", new() { ["t"] = 30_000 }, false));
        foreach (var kind in Enum.GetValues<Kind>())
        {
            Refuses(e, () => e.SetPress(0, kind));
            Refuses(e, () => e.SetPress(1, kind));
        }

        Refuses(e, () => e.InsertPress(0, Key(0, A, true), 0));
        Refuses(e, () => e.Insert(0, Move(0), 0, apart: true));
        Refuses(e, () => e.Change(2, Key(0, A, true), 0));
        Refuses(e, () => e.EditRow(0, Key(0, B, true), 0, 0));
        Assert.Throws<InvalidOperationException>(() => e.DeleteRows([0]));
        Assert.Throws<InvalidOperationException>(() => e.Delete(2));
        Assert.Equal(4, e.Actions.Count);
        Assert.False(e.CanUndo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void M2_063_Deleting_a_press_or_its_release_takes_the_partner_along(int row)
    {
        var keys = Edit(Key(0, A, true), Move(10), Key(20, A, false), Wheel(30));
        Does(keys, () => keys.DeleteRows([row]));
        Assert.Equal("move wheel", Text(keys));
        var buttons = Edit(Button(0, true), Move(10), Button(20, false), Wheel(30));
        Does(buttons, () => buttons.Delete(row));
        Assert.Equal("move wheel", Text(buttons));
    }

    [Theory]
    [InlineData(0, "+A move -A +B -B")]
    [InlineData(1, "+A move -A +B -B")]
    [InlineData(3, "move +B -B")]
    public void M2_063_Repeated_presses_are_one_hold(int row, string left)
    {
        var e = Edit(Key(0, A, true), Key(10, A, true), Move(20), Key(30, A, false), Key(40, B, true), Key(50, B, false));
        Does(e, () => e.DeleteRows([row]));
        Assert.Equal(left, Text(e));
    }

    [Fact]
    public void M2_063_Deleting_all_repeated_presses_deletes_the_release()
    {
        var e = Edit(Key(0, A, true), Key(10, A, true), Move(20), Key(30, A, false));
        Does(e, () => e.DeleteRows([0, 1]));
        Assert.Equal("move", Text(e));
    }

    [Fact]
    public void M2_063_Keys_that_differ_only_in_scan_code_or_side_are_not_partners()
    {
        var e = Edit(new KeyAction(0, 13, 28, false, true), new KeyAction(1000, 13, 28, true, true), new KeyAction(2000, 13, 28, false, false), new KeyAction(3000, 13, 28, true, false));
        Does(e, () => e.DeleteRows([0]));
        Assert.All(e.Actions, a => Assert.True(((KeyAction)a).Extended));
        Assert.Equal(2, e.Actions.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void M2_063_Another_key_on_one_half_of_a_hold_is_set_on_the_other_half(int index)
    {
        var e = Edit(Key(0, A, true), Move(10), Key(20, A, false), Wheel(30));
        Does(e, () => e.Change(index, new KeyAction(0, B, 48, true, index == 0), index == 0 ? 0 : 10_000));
        Assert.Equal("+B/48e move -B/48e wheel", Text(e));
        Assert.Equal([0L, 10_000, 20_000, 30_000], e.Actions.Select(a => a.TimeUs));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void M2_063_Another_button_keeps_the_position_and_extra_data_of_the_partner(int index)
    {
        MouseButtonAction Half(long ms, bool down, int x, string tag) => new(ms * 1000, MouseButton.Left, down, At(x)) { Extra = new() { ["tag"] = tag } };
        var e = Edit(Half(0, true, 5, "press"), Move(10), Half(20, false, 50, "release"));
        Does(e, () => e.EditRow(index, Button(0, index == 0, 99, MouseButton.Right), 0, 0));
        Assert.Equal("+Right move -Right", Text(e));
        Assert.Equal(At(index == 0 ? 99 : 5), Assert.IsType<MouseButtonAction>(e.Actions[0]).Target);
        Assert.Equal(At(index == 0 ? 50 : 99), Assert.IsType<MouseButtonAction>(e.Actions[2]).Target);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["tag"] = "press" }, e.Actions[0].Extra));
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["tag"] = "release" }, e.Actions[2].Extra));
    }

    [Fact]
    public void M2_063_Editing_a_tap_changes_both_halves()
    {
        var e = Edit(Key(0, A, true), Key(10, A, false), Wheel(20));
        Does(e, () => e.EditRow(0, Key(0, B, true), 5000, 30_000));
        Assert.Equal("+B -B wheel", Text(e));
        Assert.Equal([5000L, 35_000, 45_000], e.Actions.Select(a => a.TimeUs));
    }

    [Fact]
    public void M2_063_A_key_that_was_never_released_is_released_after_any_edit()
    {
        MacroEditor Orphan() => Edit(Key(0, Ctrl, true), Button(5, true), Wheel(10), Key(20, A, true), Key(30, A, false));
        var e = Orphan();
        Does(e, () => e.Delete(2));
        e = Orphan();
        Does(e, () => e.DeleteRows([2, 3]));
        e = Orphan();
        Does(e, () => e.Change(2, Wheel(0), 1000));
        e = Orphan();
        Does(e, () => e.EditRow(3, Key(0, B, true), 1000, 0));
        e = Orphan();
        Does(e, () => e.SetPress(3, Kind.Up));
        e = Orphan();
        Does(e, () => e.SetDelays([2, 3], 7000));
        e = Orphan();
        Does(e, () => e.Insert(3, Wheel(0), 0));
        e = Orphan();
        Does(e, () => e.InsertPress(5, Key(0, B, true), 0));
        e = Edit(Key(0, Ctrl, true), Move(1), Move(2), Move(3));
        Does(e, () => e.Simplify(null, 100));
    }

    [Fact]
    public void M2_063_A_refused_edit_changes_nothing()
    {
        var e = Edit(Key(0, A, true), Move(10), Key(20, A, false), Key(30, B, true), Key(40, B, false));
        Refuses(e, () => e.Change(0, Key(0, B, true), -1));
        Refuses(e, () => e.Change(0, Wheel(0), 0));
        Refuses(e, () => e.EditRow(3, Key(0, A, true), 0, -1));
        Refuses(e, () => e.EditRow(3, Key(0, A, true), long.MaxValue, 0));
        Refuses(e, () => e.InsertPress(0, Wheel(0), 0));
        Refuses(e, () => e.InsertPress(0, Key(0, A, true), long.MaxValue));
        var game = Edit(new MouseDeltaAction(0, 1, 1), Button(10, true), Button(20, false));
        Refuses(game, () => game.Delete(0)); // the click would jump from "at the cursor" to its stored place
    }

    /// <summary>One random action: what (0-3 key, 4-5 button, 6-8 move, 9 wheel), which key, button or place, down or up, the pause before it.</summary>
    private static MacroAction Make(int what, int which, bool down, long time, bool game) => what switch
    {
        < 4 => new KeyAction(time, which == 1 ? B : A, which == 2 ? 31 : 30, which == 3, down),
        < 6 => new MouseButtonAction(time, (MouseButton)(which % 2), down, At(which)),
        < 9 when game => new MouseDeltaAction(time, which, 1),
        < 9 => new MouseMoveAction(time, which switch { 2 => In(Notes, 1), 3 => In(Paint, 1), _ => At(which) }),
        _ => new WheelAction(time, 120, which == 0),
    };

    /// <summary>Every row in exactly one step, and exactly the joins the rules allow.</summary>
    private static void CheckView(MacroEditor e, HashSet<MacroAction> apart, string log)
    {
        var action = 0;
        foreach (var row in e.Rows)
        {
            Assert.True(row.Index == action, log);
            action += row.Paired ? 2 : 1;
        }

        Assert.True(action == e.Actions.Count, log);
        var starts = new List<int>();
        for (var r = 0; r < e.Rows.Count; r++)
        {
            var i = e.Rows[r].Index;
            var joined = r > 0 && !apart.Contains(e.Identity(i)) && !apart.Contains(e.Identity(i - 1))
                && e.Actions[i].TimeUs - e.Actions[i - 1].TimeUs < 100_000
                && (e.Actions[i - 1], e.Actions[i]) switch
                {
                    (MouseMoveAction p, MouseMoveAction n) => p.Target.Space == n.Target.Space && p.Target.InWindow?.Window == n.Target.InWindow?.Window,
                    (MouseDeltaAction, MouseDeltaAction) => true,
                    _ => false,
                };
            if (!joined) { starts.Add(r); }
        }

        Assert.True(starts.SequenceEqual(e.View.Select(v => v.Row)), log);
        var next = 0;
        foreach (var v in e.View)
        {
            Assert.True(v.Row == next && v.Count > 0, log);
            next += v.Count;
        }

        Assert.True(next == e.Rows.Count, log);
    }

    [Fact]
    public void M2_063_Random_edits_leave_nothing_held_and_are_one_undo_step_each()
    {
        long[] pauses = [0, 1000, 99_999, 100_000];
        var action = from what in Gen.Choose(0, 9)
                     from which in Gen.Choose(0, 3)
                     from down in Gen.Choose(0, 1)
                     from pause in Gen.Choose(0, 3)
                     select (what, which, down, pause);
        var operation = from op in Gen.Choose(0, 8)
                        from at in Gen.Choose(0, 999)
                        from other in Gen.Choose(0, 999)
                        from input in action
                        select (op, at, other, input);
        var gen = from length in Gen.Choose(1, 12)
                  from actions in Gen.ArrayOf(action, length)
                  from count in Gen.Choose(1, 6)
                  from operations in Gen.ArrayOf(operation, count)
                  from game in Gen.Choose(0, 3)
                  select (actions, operations, game);
        Prop.ForAll(gen.ToArbitrary(), input =>
        {
            var game = input.game == 0;
            var source = new List<MacroAction>();
            long time = 0;
            foreach (var (what, which, down, pause) in input.actions)
            {
                time += pauses[pause];
                source.Add(Make(what, which, down == 1, time, game));
            }

            var e = Edit([.. source]);
            var apart = new HashSet<MacroAction>(ReferenceEqualityComparer.Instance);
            var depth = 0;
            var log = Text(e);
            CheckView(e, apart, log);
            foreach (var (op, atSeed, otherSeed, (what, which, down, pause)) in input.operations)
            {
                if (e.Rows.Count == 0) { break; }
                var row = atSeed % e.Rows.Count;
                var index = atSeed % e.Actions.Count;
                var kind = (Kind)(otherSeed % 3);
                var delay = pauses[pause];
                // The new version of an action: the same type, another key, button or place, now and then the other direction.
                MacroAction Like(MacroAction a) => a switch
                {
                    KeyAction k => Make(0, which, k.Down ^ (otherSeed % 5 == 0), 0, game),
                    MouseButtonAction b => Make(4, which, b.Down ^ (otherSeed % 5 == 0), 0, game),
                    WheelAction => Make(9, which, false, 0, game),
                    _ => Make(6, which, false, 0, game),
                };
                var wasApart = apart.Contains(e.Identity(index));
                var rowApart = apart.Contains(e.Identity(e.Rows[row].Index));
                var heldBefore = Held(e.Actions);
                var before = Snapshot(e);
                var now = e.Press(row);
                var (name, repairs, done) = op switch
                {
                    0 => ($"DeleteRows({row},{otherSeed % e.Rows.Count})", true, e.DeleteRows(new[] { row, otherSeed % e.Rows.Count }.Distinct())),
                    1 => ($"Delete({index})", true, e.Delete(index)),
                    2 => ($"Change({index},{Text(Like(e.Actions[index]))})", true, e.Change(index, Like(e.Actions[index]), delay)),
                    3 => ($"EditRow({row},{Text(Like(e.Actions[e.Rows[row].Index]))})", true, e.EditRow(row, Like(e.Actions[e.Rows[row].Index]), delay, 5000)),
                    4 => ($"InsertPress({index},{Text(Make(what % 6, which, true, 0, game))})", false, e.InsertPress(index, Make(what % 6, which, true, 0, game), delay)),
                    5 => ($"Insert({index},move,apart)", false, e.Insert(index, Make(6, which, false, 0, game), delay, apart: true)),
                    _ => ($"SetPress({row},{kind})", true, e.SetPress(row, kind)),
                };
                log += $" | {name} -> {done}: {Text(e)}";
                var after = Snapshot(e);
                if (!done || (op >= 6 && now == kind))
                {
                    Assert.True(before.SequenceEqual(after), log);
                }
                else
                {
                    depth++;
                    Assert.True(repairs ? Held(e.Actions).Count == 0 : Held(e.Actions).IsSubsetOf(heldBefore), log);
                    Assert.True(e.Undo(), log);
                    Assert.True(before.SequenceEqual(Snapshot(e)), log);
                    Assert.True(e.Redo(), log);
                    Assert.True(after.SequenceEqual(Snapshot(e)), log);
                    if (op == 5 || (op == 2 && wasApart)) { apart.Add(e.Identity(index)); }
                    if (op == 3 && rowApart) { apart.Add(e.Identity(e.Rows[row].Index)); }
                    // A release joined with the press before it moves up by one row.
                    if (op >= 6 && kind != Kind.Up) { Assert.True((row < e.Rows.Count && e.Press(row) == kind) || (row > 0 && e.Press(row - 1) == kind), log); }
                }

                CheckView(e, apart, log);
            }

            for (; depth > 0; depth--) { Assert.True(e.Undo(), log); }
            Assert.False(e.CanUndo, log);
            Assert.True(source.SequenceEqual(e.Build().Actions, ReferenceEqualityComparer.Instance), log);
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(3000));
    }
}
