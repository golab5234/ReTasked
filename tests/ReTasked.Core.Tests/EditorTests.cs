using ReTasked.Core.Model;
using Xunit;

namespace ReTasked.Core.Tests;

public class EditorTests
{
    [Fact]
    public void M2_020_Pair_view_preserves_physical_identity_chords_and_original_timing()
    {
        var m = new Macro();
        void Key(int vk, bool down, int scan = 0, bool extended = false)
            => m.Actions.Add(new KeyAction(m.Actions.Count * 17, vk, scan, extended, down));
        Key(65, true); Key(65, false);
        Key(162, true); Key(67, true); Key(67, false); Key(162, false);
        Key(65, true); Key(66, true); Key(65, false); Key(66, false);
        Key(13, true, 28); Key(13, false, 28, true);
        Key(160, true); Key(161, false);
        Key(162, true); Key(165, true, 56, true); Key(165, false, 56, true); Key(162, false);
        var e = new MacroEditor(m);
        Assert.Equal(m.Actions.Count - 1, e.Rows.Count);
        Assert.True(e.Rows[0].Paired);
        Assert.Equal(m.Actions, e.Build().Actions);
        Assert.True(e.EditRow(0, new KeyAction(0, 13, 28, true, true), 123, 456));
        var up = Assert.IsType<KeyAction>(e.Actions[1]);
        Assert.True(up.Extended && !up.Down && up.Vk == 13 && up.ScanCode == 28);
        Assert.Equal(579, up.TimeUs);
        Assert.True(e.Undo());
        Assert.False(e.CanUndo);
        Assert.True(e.Redo());
        Assert.Equal(456, e.Delay(1));
        Assert.Equal(17, m.Actions[1].TimeUs);
    }

    [Fact]
    public void M2_020_Bulk_operations_are_atomic_and_drag_is_not_a_click()
    {
        var t = MouseTarget.FromScreen(1, 2, new MonitorInfo("test", new PixelRect(0, 0, 100, 100), 96, true));
        var e = new MacroEditor(new Macro { Actions = {
            new MouseButtonAction(5, MouseButton.Left, true, t), new MouseButtonAction(15, MouseButton.Left, false, t),
            new MouseButtonAction(16, MouseButton.Left, true, t), new MouseDeltaAction(17, 1, 2),
            new MouseButtonAction(18, MouseButton.Left, false, t) } });
        Assert.Equal(4, e.Rows.Count);
        Assert.False(e.DeleteRows([0, 2]));
        Assert.False(e.SetDelays([0, 1], long.MaxValue));
        Assert.False(e.CanUndo);
        Assert.True(e.SetDelays([0, 1], 42));
        Assert.Equal([42L, 52, 94, 95, 96], e.Actions.Select(a => a.TimeUs));
        Assert.True(e.Undo());
        Assert.Equal(18, e.Actions[^1].TimeUs);
        Assert.True(e.DeleteRows([0, 1, 3]));
        Assert.IsType<MouseDeltaAction>(Assert.Single(e.Actions));
        Assert.False(e.CanRedo);
        Assert.True(e.Undo());
        Assert.Equal(5, e.Actions.Count);
    }

    [Fact]
    public void M2_017_Editing_cannot_silently_change_how_existing_clicks_are_positioned()
    {
        var target = MouseTarget.FromScreen(1, 2, new MonitorInfo("test", new PixelRect(0, 0, 100, 100), 96, true));
        var click = new MouseButtonAction(0, MouseButton.Left, true, target);
        var delta = new MouseDeltaAction(0, 0, 0);
        var move = new MouseMoveAction(0, target);
        var desktop = new MacroEditor(new Macro { Actions = { click } });
        Assert.False(desktop.Insert(0, delta, 0));
        Assert.True(desktop.Insert(0, move, 0));
        Assert.False(desktop.Change(0, delta, 0));
        var game = new MacroEditor(new Macro { Actions = { delta, click } });
        Assert.False(game.Insert(0, move, 0));
        Assert.False(game.Delete(0));
        Assert.True(game.GameMode);
        Assert.Contains("at cursor", MacroPreview.Describe(click, game.GameMode), StringComparison.Ordinal);
        Assert.True(game.Delete(1));
        Assert.True(game.Delete(0));
        Assert.False(game.GameMode);
        Assert.True(game.Insert(0, move, 0));
    }

    [Fact]
    public void M2_017_Unknown_actions_keep_their_original_timeline()
    {
        var source = new Macro();
        source.Actions.Add(new UnknownAction(100, "future", new() { ["t"] = 100 }, true));
        var edit = new MacroEditor(source);
        Assert.True(edit.ReadOnly);
        Assert.False(edit.Insert(0, new WheelAction(0, 120, false), 20));
        Assert.False(edit.Change(0, new WheelAction(0, 120, false), 20));
        Assert.Throws<InvalidOperationException>(() => edit.Delete(0));
        Assert.True(edit.Build().HasCriticalUnknown);
    }

    [Fact]
    public void M2_017_Edit_insert_and_delete_keep_other_delays_and_the_original()
    {
        var source = new Macro { Name = "Example" };
        source.Extra["future"] = 42;
        source.Actions.Add(new WheelAction(500, 120, false) { Extra = new() { ["future"] = true } });
        source.Actions.Add(new MouseDeltaAction(625, 1, 2));
        var edit = new MacroEditor(source);
        Assert.True(edit.Change(0, new WheelAction(0, -120, true), 750));
        Assert.True(edit.Insert(1, new KeyAction(0, 65, 30, false, true), 50));
        Assert.Equal([750L, 800L, 925L], edit.Actions.Select(a => a.TimeUs));
        Assert.Equal(125, edit.Delay(2));
        edit.Delete(1);
        var result = edit.Build();
        Assert.Equal(875, result.Actions[1].TimeUs);
        Assert.Equal(-120, Assert.IsType<WheelAction>(result.Actions[0]).Delta);
        Assert.True(result.Actions[0].Extra!["future"]!.GetValue<bool>());
        Assert.Equal(42, result.Extra["future"]!.GetValue<int>());
        Assert.Equal(500, source.Actions[0].TimeUs);
        Assert.Equal(625, source.Actions[1].TimeUs);
    }

    [Fact]
    public void M2_017_Invalid_delays_cannot_partially_change_the_timeline()
    {
        var source = new Macro();
        var action = new WheelAction(10, 120, false);
        source.Actions.Add(action);
        var edit = new MacroEditor(source);
        Assert.False(edit.Insert(0, action, long.MaxValue));
        Assert.False(edit.Change(0, action, -1));
        Assert.Same(action, Assert.Single(edit.Actions));
        edit.Delete(0);
        Assert.True(edit.Insert(0, action, 0));
        Assert.Equal(0, edit.Delay(0));
    }
}
