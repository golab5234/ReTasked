using System.Text.Json.Nodes;
using ReTasked.Core.Model;
using Xunit;

namespace ReTasked.Core.Tests.Format;

public sealed class MacroPreviewTests
{
    private static readonly MonitorInfo Monitor = new(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true);

    [Fact]
    public void M1_037_Preview_lists_every_action_and_counts_window_switch_keys()
    {
        var target = MouseTarget.FromScreen(10, 20, Monitor);
        MacroAction[] actions =
        [
            new KeyAction(0, 0x5B, 0x5B, true, true), // Win
            new KeyAction(10, 0x52, 0x13, false, true), // R
            new KeyAction(20, 0x52, 0x13, false, false),
            new KeyAction(30, 0x5B, 0x5B, true, false),
            new KeyAction(40, 0xA4, 0x38, false, true), // Alt
            new KeyAction(50, 0x09, 0x0F, false, true), // Tab
            new KeyAction(60, 0x09, 0x0F, false, false),
            new KeyAction(70, 0xA4, 0x38, false, false),
            new KeyAction(80, 0x09, 0x0F, false, true), // Tab without Alt: not a switch
            new MouseButtonAction(90, MouseButton.Left, true, target),
            new MouseMoveAction(100, target),
            new UnknownAction(2_000_000, "runProgram", new JsonObject(), critical: true),
        ];

        var s = MacroPreview.Summarise(actions);

        Assert.Equal(new PreviewSummary(5, 1, 1, 2, 1, true, 2_000_000), s);
        Assert.Equal("0.000 s  key Win down", MacroPreview.Describe(actions[0]));
        Assert.Equal("0.000 s  mouse left down at (10, 20)", MacroPreview.Describe(actions[9]));
        Assert.Equal("2.000 s  unknown action \"runProgram\" (critical: playback refused)", MacroPreview.Describe(actions[^1]));
        Assert.All(actions, a => Assert.False(string.IsNullOrWhiteSpace(MacroPreview.Describe(a))));
    }
}
