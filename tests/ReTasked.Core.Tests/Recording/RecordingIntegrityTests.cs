using ReTasked.Core.Format;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

public sealed class RecordingIntegrityTests
{
    private const int VkA = 0x41;
    private static readonly MonitorLayout Layout = new([new MonitorInfo(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true)]);

    [Fact]
    public void M2_022_Keys_typed_before_the_recording_started_are_never_committed()
    {
        // The hook consumer waits while the pre-recording question is open; what was typed into it arrives after the start.
        var keys = new List<HookRecord>();
        var gate = new PrivacyGate(1000, 5000) { HookOut = keys.Add };
        gate.Classified(5000, FocusClass.Normal, 1);
        gate.AddHook(HookRecord.Key(4000, VkA, 0x1E, down: true), 5001);
        gate.AddHook(HookRecord.Key(4100, VkA, 0x1E, down: false), 5002);
        gate.AddHook(HookRecord.Mouse(4200, HookRecord.WmLButtonDown, 10, 10), 5003);
        gate.AddHook(HookRecord.Key(5100, VkA, 0x1E, down: true), 5100);
        gate.AddHook(HookRecord.Key(5200, VkA, 0x1E, down: false), 5200);
        gate.Finish(6000);
        Assert.Equal([5100L, 5200L], keys.Select(k => k.Qpc));
    }

    [Fact]
    public void M2_022_Raw_reports_from_before_the_start_are_never_committed()
    {
        var raw = new List<long>();
        var gate = new PrivacyGate(1000, 5000) { RawOut = (q, _, _, _, _) => raw.Add(q) };
        gate.Classified(5000, FocusClass.Normal, 1);
        gate.AddRaw(4999, 3, 4, false, false, 5001);
        gate.AddRaw(5001, 3, 4, false, false, 5002);
        gate.Finish(6000);
        Assert.Equal([5001L], raw);
    }

    [Fact]
    public void M2_022_Game_mode_times_never_go_back_when_raw_and_hook_arrive_out_of_order()
    {
        var recorder = new Recorder(1000, 0, Layout, MouseRecordMode.Game);
        var gate = new PrivacyGate(1000, 0) { HookOut = r => recorder.AddHook(r), RawOut = recorder.AddRaw };
        gate.Classified(0, FocusClass.Normal, 1);
        // The button reaches the gate before a raw report that was stamped earlier on the Raw Input thread.
        gate.AddHook(HookRecord.Mouse(105, HookRecord.WmLButtonDown, 10, 10), 106);
        gate.AddRaw(100, 5, 0, false, false, 107);
        gate.AddHook(HookRecord.Mouse(200, HookRecord.WmLButtonUp, 10, 10), 201);
        gate.Finish(1000);
        recorder.Finish(1000);
        var times = recorder.Snapshot().Select(a => a.TimeUs).ToList();
        Assert.Equal(times.Order(), times);
        Assert.IsType<MouseDeltaAction>(recorder.Actions[0]);
    }

    [Fact]
    public void M2_022_A_late_raw_step_after_a_committed_button_still_gives_a_readable_file()
    {
        var recorder = new Recorder(1000, 0, Layout, MouseRecordMode.Game);
        recorder.AddHook(HookRecord.Mouse(105, HookRecord.WmLButtonDown, 10, 10));
        recorder.AddRaw(100, 5, 0, false, false);
        recorder.Finish(300);
        var macro = new Macro { Name = "Recording" };
        macro.Actions.AddRange(recorder.Snapshot());
        using var s = new MemoryStream();
        MacroWriter.Write(macro, s);
        s.Position = 0;
        Assert.Equal(2, MacroReader.Read(s).Actions.Count);
    }
}
