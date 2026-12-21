using System.Text;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Rec;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;

namespace ReTasked.Core.Tests.Format;

public sealed class PixelWaitFormatTests
{
    private static PixelWaitAction Wait(long us = 50_000) =>
        new(us, -3000, 100, Left, 0x12AB34, 7, 4500, PixelTimeoutAction.Continue, hdr: true);

    private static Macro WithWait()
    {
        var m = SampleMacro();
        m.Actions.Add(Wait());
        return m;
    }

    [Fact]
    public void M2_046_A_pixel_wait_is_saved_critical_with_its_own_monitor_and_read_back_exactly()
    {
        var file = Write(WithWait());
        var json = ReadEntryText(file, MacroFormat.MacroEntry);
        Assert.Contains("\"type\":\"waitPixel\",\"t\":50000,\"critical\":true", json.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("\"color\":\"#12AB34\"", json.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        var back = Assert.IsType<PixelWaitAction>(Read(file).Actions[^1]);
        Assert.Equal((-3000, 100, 0x12AB34, 7, 4500, PixelTimeoutAction.Continue, true), (back.X, back.Y, back.Rgb, back.Tolerance, back.TimeoutMs, back.OnTimeout, back.Hdr));
        Assert.Equal(Left, back.Monitor);
        Assert.Equal(file, Write(Read(file)));
    }

    [Fact]
    public void M2_046_An_older_reader_sees_a_critical_unknown_action_and_refuses_to_play()
    {
        // What a version without pixel waits makes of the action: an unknown type with the critical flag set.
        var json = ReadEntryText(Write(WithWait()), MacroFormat.MacroEntry);
        var line = json.Split('\n').Single(l => l.Contains("waitPixel", StringComparison.Ordinal)).Trim().TrimEnd(',');
        var older = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(line)!;
        older["type"] = "waitPixelFromTheFuture";
        var unknown = Assert.IsType<UnknownAction>(ActionCodec.FromJson(older, [Primary]));
        Assert.True(unknown.Critical);
        var macro = new Macro();
        macro.Actions.Add(unknown);
        Assert.True(macro.HasCriticalUnknown);
    }

    [Theory]
    [InlineData("\"x\":-3000", "\"x\":5000")]
    [InlineData("\"color\":\"#12AB34\"", "\"color\":\"red\"")]
    [InlineData("\"tolerance\":7", "\"tolerance\":300")]
    [InlineData("\"timeoutMs\":4500", "\"timeoutMs\":0")]
    [InlineData("\"timeoutMs\":4500", "\"timeoutMs\":99999999")]
    [InlineData("\"onTimeout\":\"continue\"", "\"onTimeout\":\"later\"")]
    [InlineData("\"dpi\":144", "\"dpi\":5")]
    public void M2_046_Out_of_range_values_are_rejected_when_the_file_is_read(string good, string bad)
    {
        var file = Write(WithWait());
        var json = ReadEntryText(file, MacroFormat.MacroEntry).Replace(": ", ":", StringComparison.Ordinal);
        var lines = json.Split('\n');
        var i = Array.FindIndex(lines, l => l.Contains("waitPixel", StringComparison.Ordinal));
        Assert.Contains(good, lines[i], StringComparison.Ordinal);
        lines[i] = lines[i].Replace(good, bad, StringComparison.Ordinal);
        var broken = Zip((MacroFormat.MacroEntry, Encoding.UTF8.GetBytes(string.Join('\n', lines))));
        Assert.Throws<MacroFormatException>(() => Read(broken));
    }

    [Fact]
    public void M2_046_Preview_shows_the_wait_and_rec_export_reports_that_it_is_lost()
    {
        var m = WithWait();
        var summary = MacroPreview.Summarise(m.Actions);
        Assert.Equal(1, summary.PixelWaits);
        Assert.Contains("wait for colour #12AB34", MacroPreview.Describe(Wait()), StringComparison.Ordinal);
        Assert.Equal(1, RecExporter.LostPixelWaits(m));
        Assert.Equal(0, RecExporter.LostPixelWaits(SampleMacro()));
    }

    [Fact]
    public void M2_048_Editor_knows_when_a_wait_would_sit_between_a_press_and_its_release()
    {
        var m = new Macro();
        m.Actions.Add(new KeyAction(0, 0x41, 0x1E, false, true));
        m.Actions.Add(new KeyAction(10_000, 0x41, 0x1E, false, false));
        var editor = new MacroEditor(m);
        Assert.False(editor.InsideHeldInput(0));
        Assert.True(editor.InsideHeldInput(1));
        Assert.False(editor.InsideHeldInput(2));
        Assert.True(editor.Insert(1, Wait(0), 0));
        Assert.IsType<PixelWaitAction>(editor.Build().Actions[1]);
    }
}
