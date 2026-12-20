using FsCheck;
using FsCheck.Fluent;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;

namespace ReTasked.Core.Tests.Format;

public class MacroReaderHostileTests
{
    private static readonly byte[] ValidJson = Utf8(MacroJson());

    private static MacroFormatException Rejects(byte[] file, MacroLimits? limits = null) =>
        Assert.Throws<MacroFormatException>(() => Read(file, limits));

    [Theory]
    [InlineData("../macro2.json")]
    [InlineData("streams\\ev-0001.bin")]
    [InlineData("C:/evil.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("streams/../../x.bin")]
    [InlineData("readme.txt")]
    [InlineData("streams/ev-1.bin")]
    [InlineData("images/ABCDEF.png")]
    [InlineData("Macro.json")]
    public void M1_014_Rejects_entry_names_outside_the_whitelist(string name)
    {
        var e = Rejects(Zip((MacroFormat.MacroEntry, ValidJson), (name, [1])));
        Assert.Contains("entry name", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("9223372036854775000")]
    [InlineData("31622400000001")]
    public void M1_014_Rejects_an_action_time_longer_than_366_days(string t)
    {
        var action = "{\"type\":\"key\",\"t\":" + t + ",\"vk\":65,\"sc\":30,\"ext\":false,\"down\":true}";
        var e = Rejects(Zip((MacroFormat.MacroEntry, Utf8(MacroJson(actions: action)))));
        Assert.Contains("366 days", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Rejects_action_times_that_go_backwards()
    {
        var a = "{\"type\":\"key\",\"t\":2000,\"vk\":65,\"sc\":30,\"ext\":false,\"down\":true},{\"type\":\"key\",\"t\":1000,\"vk\":65,\"sc\":30,\"ext\":false,\"down\":false}";
        var e = Rejects(Zip((MacroFormat.MacroEntry, Utf8(MacroJson(actions: a)))));
        Assert.Contains("decrease", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Rejects_duplicate_entries()
    {
        var e = Rejects(Zip((MacroFormat.MacroEntry, ValidJson), (MacroFormat.MacroEntry, ValidJson)));
        Assert.Contains("duplicate", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Requires_macro_json_as_the_first_entry()
    {
        var bin = new byte[] { 1 };
        var streams = "[{\"name\":\"streams/ev-0001.bin\",\"sha256\":\"" + Sha256Hex(bin) + "\"}]";
        Rejects(Zip(("streams/ev-0001.bin", bin), (MacroFormat.MacroEntry, Utf8(MacroJson(streams: streams)))));
        Rejects(Zip(("streams/ev-0001.bin", bin)));
    }

    [Fact]
    public void M1_014_Rejects_too_many_entries()
    {
        var entries = new List<(string, byte[])> { (MacroFormat.MacroEntry, ValidJson) };
        for (var i = 1; i <= 10; i++)
        {
            entries.Add(($"streams/ev-{i:D4}.bin", [(byte)i]));
        }

        var e = Rejects(Zip([.. entries]), MacroLimits.Default with { MaxEntries = 10 });
        Assert.Contains("entries", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Default_entry_limit_is_10000()
    {
        Assert.Equal(10_000, MacroLimits.Default.MaxEntries);
        Assert.Equal(1L << 30, MacroLimits.Default.MaxMacroJsonBytes);
        Assert.Equal(2L << 30, MacroLimits.Default.MaxStreamBytes);
        Assert.Equal(16L << 20, MacroLimits.Default.MaxImageBytes);
        Assert.Equal(4L << 30, MacroLimits.Default.MaxTotalBytes);
    }

    [Theory]
    [InlineData("macro.json", 1024u * 1024 * 1024 + 1)]
    [InlineData("streams/ev-0001.bin", 2u * 1024 * 1024 * 1024 + 1)]
    [InlineData("images/PNG", 16u * 1024 * 1024 + 1)]
    public void M1_014_Limits_checked_before_open(string entry, uint declared)
    {
        var bin = new byte[] { 7, 7, 7 };
        var png = Png(2, 2);
        var pngName = "images/" + Sha256Hex(png) + ".png";
        var json = MacroJson(
            streams: "[{\"name\":\"streams/ev-0001.bin\",\"sha256\":\"" + Sha256Hex(bin) + "\"}]",
            images: "[{\"name\":\"" + pngName + "\",\"sha256\":\"" + Sha256Hex(png) + "\"}]");
        var zip = Zip((MacroFormat.MacroEntry, Utf8(json)), ("streams/ev-0001.bin", bin), (pngName, png));
        Read(zip);

        var name = entry == "images/PNG" ? pngName : entry;
        var e = Rejects(PatchDeclaredSize(zip, name, declared));
        Assert.Contains("too large", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Rejects_more_than_4GiB_in_total()
    {
        var entries = new List<(string, byte[])>();
        var manifest = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var bin = new byte[] { (byte)i };
            entries.Add(($"streams/ev-{i:D4}.bin", bin));
            manifest.Add("{\"name\":\"streams/ev-" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ".bin\",\"sha256\":\"" + Sha256Hex(bin) + "\"}");
        }

        entries.Insert(0, (MacroFormat.MacroEntry, Utf8(MacroJson(streams: "[" + string.Join(",", manifest) + "]"))));
        var zip = Zip([.. entries]);
        for (var i = 1; i <= 3; i++)
        {
            zip = PatchDeclaredSize(zip, $"streams/ev-{i:D4}.bin", 1536u * 1024 * 1024);
        }

        var e = Rejects(zip);
        Assert.Contains("in total", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Rejects_an_entry_larger_than_its_declared_size()
    {
        var e = Rejects(PatchDeclaredSize(Zip((MacroFormat.MacroEntry, ValidJson)), MacroFormat.MacroEntry, 10));
        Assert.NotNull(e.Message);
    }

    [Fact]
    public void M1_014_Rejects_sha256_mismatch_and_unlisted_or_missing_entries()
    {
        var bin = new byte[] { 1, 2, 3 };
        var wrong = "[{\"name\":\"streams/ev-0001.bin\",\"sha256\":\"" + Sha256Hex([9]) + "\"}]";
        Assert.Contains("SHA-256", Rejects(Zip((MacroFormat.MacroEntry, Utf8(MacroJson(streams: wrong))), ("streams/ev-0001.bin", bin))).Message, StringComparison.Ordinal);

        Assert.Contains("not listed", Rejects(Zip((MacroFormat.MacroEntry, ValidJson), ("streams/ev-0001.bin", bin))).Message, StringComparison.Ordinal);

        var listed = "[{\"name\":\"streams/ev-0001.bin\",\"sha256\":\"" + Sha256Hex(bin) + "\"}]";
        Assert.Contains("missing", Rejects(Zip((MacroFormat.MacroEntry, Utf8(MacroJson(streams: listed))))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_014_Rejects_image_whose_name_is_not_its_hash()
    {
        var png = Png(2, 2);
        var other = "images/" + Sha256Hex([1]) + ".png";
        var json = MacroJson(images: "[{\"name\":\"" + other + "\",\"sha256\":\"" + Sha256Hex([1]) + "\"}]");
        Assert.Contains("SHA-256", Rejects(Zip((MacroFormat.MacroEntry, Utf8(json)), (other, png))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(16_385, 10, false)]
    [InlineData(10, 100_000, false)]
    [InlineData(1, 1, true)]
    public void M1_014_Checks_png_header_and_dimensions(int w, int h, bool garbage)
    {
        var png = Png(Math.Max(w, 1), Math.Max(h, 1));
        if (garbage)
        {
            png[1] = (byte)'X';
        }
        else if (w == 0)
        {
            png[12] = (byte)'X';
        }
        else
        {
            png = Png(w, h);
        }

        var name = "images/" + Sha256Hex(png) + ".png";
        var json = MacroJson(images: "[{\"name\":\"" + name + "\",\"sha256\":\"" + Sha256Hex(png) + "\"}]");
        Assert.Contains("PNG", Rejects(Zip((MacroFormat.MacroEntry, Utf8(json)), (name, png))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a zip at all")]
    [InlineData("")]
    public void M1_014_Rejects_files_that_are_not_zip(string content) => Rejects(Utf8(content));

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"format\":\"other\",\"formatVersion\":1,\"minReaderVersion\":1}")]
    [InlineData("{\"format\":\"retasked-macro\",\"formatVersion\":1,\"minReaderVersion\":1,\"actions\":[{\"type\":\"key\",\"t\":-1,\"vk\":1,\"sc\":1,\"ext\":false,\"down\":true}]}")]
    [InlineData("{\"format\":\"retasked-macro\",\"formatVersion\":1,\"minReaderVersion\":1,\"actions\":[{\"type\":\"move\",\"t\":1,\"x\":1,\"y\":1,\"mon\":3,\"nx\":0.5,\"ny\":0.5}]}")]
    [InlineData("{\"format\":\"retasked-macro\",\"formatVersion\":1,\"minReaderVersion\":1,\"actions\":[{\"type\":\"key\",\"t\":1}]}")]
    [InlineData("{\"format\":\"retasked-macro\",\"formatVersion\":1,\"minReaderVersion\":1,\"actions\":[{\"t\":1}]}")]
    public void M1_014_Rejects_bad_macro_json(string json) => Rejects(Zip((MacroFormat.MacroEntry, Utf8(json))));

    [Fact]
    public void M1_014_Fuzz_mutated_files_fail_only_with_a_format_error()
    {
        var m = SampleMacro();
        var png = Png(3, 3);
        m.Images[Sha256Hex(png)] = png;
        m.Streams["streams/ev-0001.bin"] = [5, 6, 7];
        var valid = Write(m);

        var mutation = from pos in Gen.Choose(0, valid.Length - 1)
                       from value in Gen.Choose(0, 255)
                       select (pos, value);
        var gen = from count in Gen.Choose(1, 8)
                  from muts in Gen.ArrayOf(mutation, count)
                  from length in Gen.Choose(1, valid.Length)
                  select (muts, length);
        Prop.ForAll(gen.ToArbitrary(), input =>
        {
            var (muts, length) = input;
            var file = valid[..length];
            foreach (var (pos, value) in muts)
            {
                if (pos < file.Length)
                {
                    file[pos] = (byte)value;
                }
            }

            try
            {
                Read(file);
            }
            catch (MacroFormatException)
            {
            }
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(1500));
    }

    [Fact]
    public void M1_014_Fuzz_random_bytes_fail_only_with_a_format_error()
    {
        Prop.ForAll(ArbMap.Default.ArbFor<byte[]>(), bytes =>
        {
            try
            {
                Read(bytes);
            }
            catch (MacroFormatException)
            {
            }
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(500));
    }

    [Fact]
    public void M1_014_Unknown_monitor_index_is_rejected_not_crashing()
    {
        var m = new Macro();
        m.Actions.Add(new MouseMoveAction(0, MouseTarget.FromScreen(1, 1, Primary)));
        var json = ReadEntryText(Write(m), MacroFormat.MacroEntry).Replace("\"mon\":0", "\"mon\":-1", StringComparison.Ordinal);
        Rejects(Zip((MacroFormat.MacroEntry, Utf8(json))));
    }
}
