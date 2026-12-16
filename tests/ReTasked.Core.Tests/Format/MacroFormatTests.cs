using System.Text.Json.Nodes;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;

namespace ReTasked.Core.Tests.Format;

public class MacroFormatTests
{
    [Fact]
    public void M1_015_Roundtrip_keeps_every_known_action()
    {
        var m = SampleMacro();
        m.Capabilities.Add("image");
        var png = Png(4, 3);
        m.Images[Sha256Hex(png)] = png;
        m.Streams["streams/ev-0001.bin"] = [1, 2, 3, 4, 5];

        var back = Read(Write(m));

        Assert.Equal(Write(m), Write(back));
        Assert.Equal("sample", back.Name);
        Assert.Equal(["image"], back.Capabilities);
        Assert.Equal(m.Actions.Count, back.Actions.Count);
        var click = Assert.IsType<MouseButtonAction>(back.Actions[4]);
        Assert.Equal(new MouseTarget(-10, 5, Left, 0.5, 0.25, CoordSpace.Client, 0.125, 0.75), click.Target);
        var key = Assert.IsType<KeyAction>(back.Actions[1]);
        Assert.Equal((15_625L, 0x41, 0x1E, false, false), (key.TimeUs, key.Vk, key.ScanCode, key.Extended, key.Down));
        Assert.Equal(png, back.Images[Sha256Hex(png)]);
        Assert.Equal([1, 2, 3, 4, 5], back.Streams["streams/ev-0001.bin"]);
    }

    [Fact]
    public void M1_015_Unknown_keys_and_actions_roundtrip()
    {
        var actions = "{\"type\":\"key\",\"t\":5,\"vk\":65,\"sc\":30,\"ext\":false,\"down\":true,\"future\":{\"a\":[1,2]}},"
            + "{\"type\":\"teleport\",\"t\":9,\"critical\":true,\"where\":\"moon\"},"
            + "{\"type\":\"hint\",\"t\":10,\"text\":\"za\u017C\u00F3\u0142\u0107\"}";
        var json = MacroJson(",\"author\":{\"nick\":\"n\"}", actions);
        var m = Read(Zip((MacroFormat.MacroEntry, Utf8(json))));

        Assert.Equal("{\"a\":[1,2]}", m.Actions[0].Extra!["future"]!.ToJsonString());
        var tp = Assert.IsType<UnknownAction>(m.Actions[1]);
        Assert.Equal(("teleport", true, 9L), (tp.Type, tp.Critical, tp.TimeUs));
        Assert.False(Assert.IsType<UnknownAction>(m.Actions[2]).Critical);
        Assert.True(m.HasCriticalUnknown);

        var again = Read(Write(m));
        Assert.Equal("{\"nick\":\"n\"}", again.Extra["author"]!.ToJsonString());
        Assert.Equal("{\"a\":[1,2]}", again.Actions[0].Extra!["future"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(tp.Raw, Assert.IsType<UnknownAction>(again.Actions[1]).Raw));
        Assert.Equal("za\u017C\u00F3\u0142\u0107", Assert.IsType<UnknownAction>(again.Actions[2]).Raw["text"]!.GetValue<string>());
    }

    [Fact]
    public void M1_015_Writer_puts_macro_json_first_with_one_action_per_line()
    {
        var file = Write(SampleMacro());
        using var za = new System.IO.Compression.ZipArchive(new MemoryStream(file));
        Assert.Equal(MacroFormat.MacroEntry, za.Entries[0].FullName);

        var lines = ReadEntryText(file, MacroFormat.MacroEntry).Split('\n');
        Assert.StartsWith("{", lines[0]);
        Assert.Equal("  \"format\": \"retasked-macro\",", lines[1]);
        Assert.Equal("  \"formatVersion\": 1,", lines[2]);
        Assert.Equal(7, lines.Count(l => l.StartsWith("    {\"type\":", StringComparison.Ordinal)));
    }

    [Fact]
    public void M1_015_Frozen_v1_fixture_opens()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "frozen-v1-macro.json"));
        var m = Read(Zip((MacroFormat.MacroEntry, Utf8(json))));

        Assert.Equal("frozen v1", m.Name);
        Assert.Equal(4, m.Actions.Count);
        var move = Assert.IsType<MouseMoveAction>(m.Actions[2]);
        Assert.Equal(new PixelPoint(-1920, 300), new PixelPoint(move.Target.X, move.Target.Y));
        Assert.Equal(@"\\.\DISPLAY2", move.Target.Monitor.Id);
        Assert.Equal(144, move.Target.Monitor.Dpi);
        Assert.False(m.HasCriticalUnknown);
    }

    [Fact]
    public void M1_015_Writer_reproduces_the_frozen_v1_fixture_exactly()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "frozen-v1-macro.json")).ReplaceLineEndings("\n");
        var written = ReadEntryText(Write(Read(Zip((MacroFormat.MacroEntry, Utf8(json))))), MacroFormat.MacroEntry);
        Assert.Equal(json, written);
    }

    [Fact]
    public void M1_015_Migrator_chain_upgrades_a_frozen_older_fixture()
    {
        // The format has only version 1 so far: this proves the mechanism with a test chain on a frozen version-0 document.
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "frozen-v0-test-macro.json"));
        var chain = new[] { new MacroMigration(0, root => { root["name"] = root["title"]!.GetValue<string>(); root.Remove("title"); }) };
        var root = (JsonObject)JsonNode.Parse(json)!;

        MacroMigrations.Upgrade(root, chain);

        Assert.Equal(1, root["formatVersion"]!.GetValue<int>());
        Assert.Equal("old title", root["name"]!.GetValue<string>());
        Assert.Null(root["title"]);
    }

    [Fact]
    public void M1_015_Missing_migration_step_is_a_clear_error()
    {
        var root = (JsonObject)JsonNode.Parse("{\"formatVersion\":0}")!;
        var e = Assert.Throws<MacroFormatException>(() => MacroMigrations.Upgrade(root, []));
        Assert.Contains("version 0", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_015_Newer_min_reader_version_is_rejected_with_a_message()
    {
        var json = MacroJson().Replace("\"minReaderVersion\":1", "\"minReaderVersion\":7", StringComparison.Ordinal);
        var e = Assert.Throws<MacroFormatException>(() => Read(Zip((MacroFormat.MacroEntry, Utf8(json)))));
        Assert.Contains("newer", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_015_Newer_format_version_with_old_min_reader_opens()
    {
        var json = MacroJson(",\"newThing\":1").Replace("\"formatVersion\":1", "\"formatVersion\":3", StringComparison.Ordinal);
        var m = Read(Zip((MacroFormat.MacroEntry, Utf8(json))));
        Assert.Equal(1, m.Extra["newThing"]!.GetValue<int>());
    }

    [Fact]
    public void M1_015_Large_macro_roundtrip_100k()
    {
        var m = new Macro { Name = "big" };
        for (var i = 0; i < 100_000; i++)
        {
            m.Actions.Add(i % 2 == 0
                ? new MouseMoveAction(i * 1000L, MouseTarget.FromScreen(i % 2560, i % 1440, Primary))
                : new KeyAction(i * 1000L, 0x20, 0x39, false, i % 4 == 1));
        }

        var file = Write(m);
        var back = Read(file);

        Assert.Equal(100_000, back.Actions.Count);
        Assert.Equal(file, Write(back));
    }
}
