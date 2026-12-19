using ReTasked.Core.Model;
using Xunit;

namespace ReTasked.Core.Tests;

public class EditorTests
{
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
