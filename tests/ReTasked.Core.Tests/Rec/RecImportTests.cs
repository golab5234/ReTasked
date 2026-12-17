using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Rec;
using Xunit;
using static ReTasked.Core.Tests.Rec.RecFixtureFactory;

namespace ReTasked.Core.Tests.Rec;

public class RecImportTests
{
    private static readonly RecImportOptions Owner = new(2560, 1440, 150); // logical range of the owner's files, 3840 px at 150%
    private static readonly RecImportOptions Plain = new(1920, 1080, 100);

    public static TheoryData<string, int> Shapes => new() { { "keyboard", 27 }, { "click", 143 }, { "movement", 443 } };

    private static List<RecRecord> Shape(string name) => name switch
    {
        "keyboard" => Keyboard(),
        "click" => Click(),
        _ => Movement(),
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void M1_010_Sample_shaped_files_import_with_their_record_counts(string shape, int records)
    {
        var file = ToBytes(Shape(shape));
        Assert.Equal(records * 20, file.Length);

        var result = RecImporter.Import(file, Owner);

        Assert.Equal(records, result.RecordCount);
        Assert.True(result.OrphanKeyDownRemoved);
        Assert.Equal(records - 1, result.Macro.Actions.Count);
        Assert.DoesNotContain(result.Macro.Actions, a => a is KeyAction { Vk: 0x77 });
    }

    [Fact]
    public void M1_010_Keyboard_records_keep_vk_scan_code_and_direction()
    {
        var actions = RecImporter.Import(ToBytes(Keyboard()), Owner).Macro.Actions;
        var first = Assert.IsType<KeyAction>(actions[0]);
        var second = Assert.IsType<KeyAction>(actions[1]);
        Assert.Equal(('A', 0x10, true, false), ((char)first.Vk, first.ScanCode, first.Down, first.Extended));
        Assert.Equal(('A', 0x10, false), ((char)second.Vk, second.ScanCode, second.Down));
    }

    [Fact]
    public void M1_010_Time_is_relative_to_the_first_record_in_microseconds()
    {
        var actions = RecImporter.Import(ToBytes(Keyboard()), Owner).Macro.Actions;
        Assert.Equal([0L, 16_000L, 31_000L, 47_000L], actions.Take(4).Select(a => a.TimeUs));
    }

    [Fact]
    public void M1_010_Tick_wrap_is_unsigned()
    {
        var file = ToBytes(Movement(startTick: 0xFFFF_FF00)); // GetTickCount wraps after ~49.7 days, inside this file
        var actions = RecImporter.Import(file, Owner).Macro.Actions;

        var deltas = actions.Zip(actions.Skip(1), (a, b) => b.TimeUs - a.TimeUs).ToList();
        Assert.All(deltas, d => Assert.True(d is 15_000 or 16_000, "delta " + d));
        Assert.Equal(actions.Count - 1, deltas.Count);
    }

    [Fact]
    public void M1_010_Logical_coordinates_become_physical_pixels()
    {
        var actions = RecImporter.Import(ToBytes(Movement()), Owner).Macro.Actions.Cast<MouseMoveAction>().ToList();
        var first = actions[0].Target;
        var last = actions[^1].Target;

        Assert.Equal(new PixelPoint(0, 2159), new PixelPoint(first.X, first.Y));
        Assert.Equal(new PixelPoint(3839, 0), new PixelPoint(last.X, last.Y));
        Assert.Equal(new PixelRect(0, 0, 3840, 2160), first.Monitor.Bounds);
        Assert.Equal(144, first.Monitor.Dpi);
        Assert.True(first.Monitor.Primary);
        Assert.InRange(last.Nx, 0.999, 1.0);
    }

    [Fact]
    public void M1_010_Clicks_map_to_left_and_right_buttons()
    {
        var buttons = RecImporter.Import(ToBytes(Click()), Plain).Macro.Actions.OfType<MouseButtonAction>().ToList();
        Assert.Equal(16, buttons.Count);
        Assert.Equal((MouseButton.Left, true), (buttons[0].Button, buttons[0].Down));
        Assert.Equal((MouseButton.Left, false), (buttons[1].Button, buttons[1].Down));
        Assert.Equal((MouseButton.Right, true), (buttons[2].Button, buttons[2].Down));
        Assert.Equal((MouseButton.Right, false), (buttons[3].Button, buttons[3].Down));
    }

    [Fact]
    public void M1_010_Only_a_trailing_keydown_is_removed()
    {
        var recs = Keyboard();
        recs.RemoveAt(recs.Count - 1); // ends with a KEYUP now
        var result = RecImporter.Import(ToBytes(recs), Plain);
        Assert.False(result.OrphanKeyDownRemoved);
        Assert.Equal(26, result.Macro.Actions.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(19)]
    [InlineData(21)]
    [InlineData(24 * 3)]
    public void M1_010_Length_must_be_a_multiple_of_20(int length)
    {
        var e = Assert.Throws<MacroFormatException>(() => RecImporter.Import(new byte[length], Plain));
        Assert.Contains("20", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_010_Empty_and_oversized_files_are_rejected()
    {
        Assert.Throws<MacroFormatException>(() => RecImporter.Import([], Plain));
        var big = new byte[(64 * 1024 * 1024) + 20];
        var e = Assert.Throws<MacroFormatException>(() => RecImporter.Import(big, Plain));
        Assert.Contains("too large", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x0000u, 1u, 1u)] // not a supported message
    [InlineData(0x0203u, 1u, 1u)] // double click is never journaled
    [InlineData(0x020Au, 1u, 1u)] // wheel: TinyTask does not record it
    [InlineData(0x0200u, 40_000u, 1u)] // coordinate out of range
    [InlineData(0x0200u, 1u, 0xFFFF_0000u)]
    [InlineData(0x0100u, 0u, 0u)] // VK 0
    [InlineData(0x0100u, 0xFFu, 0u)] // VK 255
    public void M1_010_Garbage_records_are_rejected(uint msg, uint paramL, uint paramH)
    {
        var recs = Keyboard();
        recs.Insert(3, new RecRecord(msg, paramL, paramH, recs[2].Time));
        Assert.Throws<MacroFormatException>(() => RecImporter.Import(ToBytes(recs), Plain));
    }

    [Fact]
    public void M1_010_Scale_outside_100_to_500_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RecImporter.Import(ToBytes(Keyboard()), new RecImportOptions(1920, 1080, 99)));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void M1_010_Export_and_reimport_give_identical_data(string shape, int records)
    {
        foreach (var options in new[] { Owner, Plain, new RecImportOptions(2048, 1152, 125), new RecImportOptions(1280, 720, 300) })
        {
            var original = Shape(shape);
            original.RemoveAt(original.Count - 1); // what .rec expresses after the orphan stop key is dropped
            var macro = RecImporter.Import(ToBytes(original), options).Macro;

            var exported = RecExporter.Export(macro, options.ScalePercent);
            var back = FromBytes(exported);

            Assert.Equal(records - 1, back.Count);
            var t0 = original[0].Time;
            Assert.Equal(
                original.Select(r => (r.Msg, r.ParamL, r.ParamH, unchecked(r.Time - t0))),
                back.Select(r => (r.Msg, r.ParamL, r.ParamH, r.Time)));
            Assert.Equal(exported, RecExporter.Export(RecImporter.Import(exported, options).Macro, options.ScalePercent));
        }
    }

    [Fact]
    public void M1_010_Export_is_lossy_for_what_rec_cannot_express()
    {
        var m = RecImporter.Import(ToBytes(Click()), Plain).Macro;
        var count = m.Actions.Count;
        var target = ((MouseMoveAction)m.Actions[0]).Target;
        m.Actions.Add(new WheelAction(10_000_000, 120, false));
        m.Actions.Add(new MouseButtonAction(10_000_001, MouseButton.X1, true, target));
        m.Actions.Add(new UnknownAction(10_000_002, "future", [], false));

        Assert.Equal(count, FromBytes(RecExporter.Export(m, 100)).Count);
    }

    [Theory]
    [InlineData(2560, 1440, 1000, 500, 125, 125)] // fits the current scaling: keep it
    [InlineData(2560, 1440, 2500, 500, 125, 100)] // beyond 2048 logical px: only 100% fits
    [InlineData(3840, 2160, 1800, 900, 175, 175)] // 2194 x 1234 logical at 175%: fits
    [InlineData(3840, 2160, 3000, 900, 175, 125)] // beyond 2194 (175%) and 2560 (150%), inside 3072 (125%)
    [InlineData(1920, 1080, 30000, 900, 100, 100)] // nothing fits: 100%
    public void M1_011_Rec_import_suggests_a_scale_from_the_coordinate_range(int w, int h, int maxX, int maxY, int current, int expected)
    {
        var data = ToBytes([new RecRecord(0x200, 10, 10, 1), new RecRecord(0x201, (uint)maxX, (uint)maxY, 2), new RecRecord(0x100, 0x41, 0x1E, 3)]);
        Assert.Equal(expected, RecImporter.SuggestScale(data, w, h, current));
    }
}