using System.Buffers.Binary;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Rec;
using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Mapping;

public sealed class MonitorChangeTests
{
    private static MonitorInfo Mon(string id, int x, int y, int w, int h, bool primary = false) => new(id, new PixelRect(x, y, w, h), 96, primary);

    private static byte[] Rec(params (uint Msg, int X, int Y, uint Time)[] records)
    {
        var b = new byte[records.Length * RecImporter.RecordSize];
        for (var i = 0; i < records.Length; i++)
        {
            var r = b.AsSpan(i * RecImporter.RecordSize);
            BinaryPrimitives.WriteUInt32LittleEndian(r, records[i].Msg);
            BinaryPrimitives.WriteInt32LittleEndian(r[4..], records[i].X);
            BinaryPrimitives.WriteInt32LittleEndian(r[8..], records[i].Y);
            BinaryPrimitives.WriteUInt32LittleEndian(r[12..], records[i].Time);
        }

        return b;
    }

    [Fact]
    public void M2_030_A_swapped_display_number_does_not_move_clicks_to_the_other_monitor()
    {
        // Recorded on the right monitor, then the cables were swapped: Windows renumbered DISPLAYn but kept both monitors in place.
        var recordedOn = Mon(@"\\.\DISPLAY2", 1920, 0, 1920, 1080);
        var now = new MonitorLayout([Mon(@"\\.\DISPLAY2", 0, 0, 1920, 1080, primary: true), Mon(@"\\.\DISPLAY1", 1920, 0, 1920, 1080)]);
        Assert.Equal(new PixelPoint(2500, 300), CoordinateMapper.Map(MouseTarget.FromScreen(2500, 300, recordedOn), now));
    }

    [Fact]
    public void M2_030_A_point_outside_its_recorded_monitor_keeps_its_relative_place_instead_of_sticking_to_the_edge()
    {
        // A TinyTask point on a second monitor at the right of a 1920 px primary, played on a 2560 px primary.
        var recordedOn = Mon("rec-import", 0, 0, 1920, 1080, primary: true);
        var now = new MonitorLayout([Mon(@"\\.\DISPLAY1", 0, 0, 2560, 1440, primary: true), Mon(@"\\.\DISPLAY2", 2560, 0, 2560, 1440)]);
        var near = CoordinateMapper.Map(MouseTarget.FromScreen(2100, 500, recordedOn), now);
        var far = CoordinateMapper.Map(MouseTarget.FromScreen(3000, 500, recordedOn), now);
        Assert.True(near.X >= 2560 && far.X > near.X, near + " " + far);
    }

    [Fact]
    public void M2_032_A_monitor_added_during_a_recording_is_used_for_the_next_clicks()
    {
        var recorder = new Recorder(1000, 0, new MonitorLayout([Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true)]), MouseRecordMode.Desktop);
        var left = Mon(@"\\.\DISPLAY2", -1920, 0, 1920, 1080);
        recorder.Layout = new MonitorLayout([Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true), left]);
        recorder.AddHook(HookRecord.Mouse(10, HookRecord.WmLButtonDown, -100, 50));
        Assert.Equal(left, ((MouseButtonAction)recorder.Actions[0]).Target.Monitor);
    }

    [Fact]
    public void M2_030_A_negative_coordinate_does_not_spoil_the_suggested_scale()
    {
        var data = Rec((0x200, -5, 10, 1000), (0x200, 1000, 500, 1010));
        Assert.Equal(150, RecImporter.SuggestScale(data, 1920, 1080, 150));
    }

    [Fact]
    public void M2_030_The_import_screen_has_the_exact_physical_size_at_175_percent()
    {
        var data = Rec((0x200, 100, 100, 1000));
        var options = new RecImportOptions(RecImporter.LogicalSize(1920, 175), RecImporter.LogicalSize(1080, 175), 175, PhysicalWidth: 1920, PhysicalHeight: 1080);
        var move = (MouseMoveAction)RecImporter.Import(data, options).Macro.Actions[0];
        Assert.Equal(new PixelRect(0, 0, 1920, 1080), move.Target.Monitor.Bounds);
    }

    [Fact]
    public void M2_030_A_clock_that_went_back_does_not_become_a_49_day_pause()
    {
        var data = Rec((0x200, 10, 10, 5000), (0x200, 20, 20, 4000), (0x200, 30, 30, 4100));
        var actions = RecImporter.Import(data, new RecImportOptions(1920, 1080)).Macro.Actions;
        Assert.Equal([0L, 0L, 100_000L], actions.Select(a => a.TimeUs));
    }
}
