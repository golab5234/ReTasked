using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Rec;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;

namespace ReTasked.Core.Tests.Format;

public sealed class TypeTextFormatTests
{
    // Polish letters, quotes and a backslash, an emoji outside the BMP, a tab and two lines
    private const string Sample = "Za\u017C\u00F3\u0142\u0107 g\u0119\u015Bl\u0105 \"ja\u017A\u0144\" \\ \U0001F600\tx\ny";

    private static Macro With(string text)
    {
        var m = SampleMacro();
        m.Actions.Add(new TypeTextAction(50_000, text));
        return m;
    }

    [Fact]
    public void M2_052_Typed_text_is_saved_critical_and_read_back_exactly()
    {
        var file = Write(With(Sample));
        Assert.Contains("\"type\":\"typeText\",\"t\":50000,\"critical\":true", ReadEntryText(file, MacroFormat.MacroEntry).Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(Sample, Assert.IsType<TypeTextAction>(Read(file).Actions[^1]).Text);
        Assert.Equal(file, Write(Read(file)));
    }

    [Fact]
    public void M2_052_The_longest_text_round_trips_and_one_character_more_is_refused()
    {
        var longest = new string('\u0142', TypeTextAction.MaxLength);
        Assert.Equal(longest, Assert.IsType<TypeTextAction>(Read(Write(With(longest))).Actions[^1]).Text);
        Assert.Throws<MacroFormatException>(() => Read(Write(With(longest + "a"))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\0b")]
    [InlineData("a\rb")]
    [InlineData("a\u001Bb")] // Esc
    [InlineData("a\bb")]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0085b")]
    public void M2_052_Empty_text_and_control_characters_are_refused(string text) =>
        Assert.Throws<MacroFormatException>(() => Read(Write(With(text))));

    [Theory]
    [InlineData("""{"type":"typeText","t":0,"critical":true,"text":"a\ud83d"}""")]
    [InlineData("""{"type":"typeText","t":0,"critical":true,"text":"\ude00a"}""")]
    [InlineData("""{"type":"typeText","t":0,"critical":true,"text":5}""")]
    [InlineData("""{"type":"typeText","t":0,"critical":true}""")]
    public void M2_052_Half_characters_and_wrong_types_are_a_format_error_not_a_crash(string json) =>
        Assert.Throws<MacroFormatException>(() => ActionCodec.FromJson((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!, [Primary]));

    [Fact]
    public void M2_054_The_preview_shows_the_whole_text_and_makes_hidden_characters_visible()
    {
        var text = "run\u202Egnp\u200B\u00A0x\tq\n" + new string('z', 500) + "END";
        var lines = MacroPreview.Lines([new TypeTextAction(0, text), new KeyAction(1, 0x41, 0x1E, false, true)]).ToList();
        Assert.Contains("type text (" + text.Length + " characters)", lines[0], StringComparison.Ordinal);
        Assert.Equal("run<U+202E>gnp<U+200B><U+00A0>x<Tab>q<Enter>", lines[1].Trim());
        Assert.Equal(new string('z', 500) + "END", string.Concat(lines.Skip(2).SkipLast(1).Select(l => l.Trim())));
        Assert.Contains("key A down", lines[^1], StringComparison.Ordinal);
        Assert.Equal(text.Length, MacroPreview.Summarise([new TypeTextAction(0, text)]).TypedCharacters);
    }

    [Fact]
    public void M2_054_Letters_and_symbols_that_look_like_nothing_are_shown_as_codes()
    {
        foreach (var c in new[] { 0x034F, 0x115F, 0x1160, 0x2800, 0x3164, 0xFFA0, 0xFE0F, 0xE0100 })
        {
            Assert.Equal("a<U+" + c.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + ">b", TypeTextAction.Printable("a" + char.ConvertFromUtf32(c) + "b"));
        }

        Assert.Equal("za\u017C\u00F3\u0142\u0107 \U0001F600", TypeTextAction.Printable("za\u017C\u00F3\u0142\u0107 \U0001F600"));
    }

    [Fact]
    public void M2_052_An_export_to_rec_reports_the_text_it_loses()
    {
        var m = new Macro { Actions = { new TypeTextAction(0, "abc") } };
        Assert.Equal(1, RecExporter.LostActions(m));
        Assert.Empty(RecExporter.Export(m));
    }

    [Fact]
    public void M2_054_The_editor_inserts_and_changes_a_text_with_undo()
    {
        var edit = new MacroEditor(new Macro());
        Assert.True(edit.Insert(0, new TypeTextAction(0, "one"), 5));
        Assert.True(edit.EditRow(0, new TypeTextAction(0, "two"), 7, 0));
        Assert.Equal("two", Assert.IsType<TypeTextAction>(edit.Build().Actions[0]).Text);
        Assert.True(edit.Undo());
        Assert.Equal("one", Assert.IsType<TypeTextAction>(edit.Build().Actions[0]).Text);
    }
}
