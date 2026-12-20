using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

public sealed class RecordingTests
{
    private const long F = 10_000_000;
    private static readonly InputSignature Sig = new(0x1234_5678);
    private static readonly MonitorLayout Layout = new([new MonitorInfo(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true)]);

    private static HookEventFilter Filter(params int[] hotkeys) => new(Sig) { OwnHotkeyVks = hotkeys.ToHashSet() };

    [Fact]
    public void M2_019_Taskbar_activation_on_button_down_does_not_leave_an_orphan_release()
    {
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Desktop);
        r.AddHook(HookRecord.Mouse(F, HookRecord.WmLButtonDown, 40, 60));
        r.ExcludeClick(F, new PixelPoint(40, 60));
        r.AddHook(HookRecord.Mouse(2 * F, HookRecord.WmLButtonUp, 45, 60));
        Assert.Empty(r.Snapshot());
    }

    [Fact]
    public void M2_019_Window_commands_filter_only_the_matching_click_even_if_the_hook_arrives_late()
    {
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Desktop);
        r.AddHook(HookRecord.Mouse(10, HookRecord.WmLButtonDown, 5, 5));
        r.AddHook(HookRecord.Mouse(20, HookRecord.WmLButtonUp, 5, 5));
        r.AddHook(HookRecord.Mouse(F, HookRecord.WmLButtonDown, 40, 60));
        r.ExcludeClick(2 * F, new PixelPoint(40, 60));
        r.AddHook(HookRecord.Mouse(2 * F - 1, HookRecord.WmLButtonUp, 40, 60));
        r.AddHook(HookRecord.Mouse(3 * F, HookRecord.WmLButtonDown, 40, 60));
        r.AddHook(HookRecord.Mouse(4 * F, HookRecord.WmLButtonUp, 40, 60));
        r.ExcludeClick(4 * F, new PixelPoint(50, 80));
        Assert.Equal([1L, 2L, 3000000L, 4000000L], r.Snapshot().Select(a => a.TimeUs));
    }

    [Fact]
    public void M1_029_Own_playback_is_recognised_by_the_signature()
    {
        var f = Filter();
        Assert.Equal(FilterVerdict.OwnPlayback, f.Classify(HookRecord.Key(1, 0x41, 0x1E, true, injected: true, extra: Sig.Value)));
        // the mouse hook carries only the low 32 bits
        Assert.Equal(FilterVerdict.OwnPlayback, f.Classify(HookRecord.Mouse(1, HookRecord.WmMouseMove, 5, 5, injected: true, extra: Sig.Nonce)));
        // the AutoHotkey marker or another nonce is not ours
        Assert.Equal(FilterVerdict.Injected, f.Classify(HookRecord.Key(2, 0x41, 0x1E, true, injected: true, extra: 0xFFC3D44F)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputSignature(0xFFC3D44F));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputSignature(0));
        var s = InputSignature.NewSession();
        Assert.Equal(InputSignature.Constant, (uint)(s.Value >> 32));
    }

    [Fact]
    public void M1_029_Injected_input_of_other_tools_skipped_unless_enabled()
    {
        var f = Filter();
        var other = HookRecord.Mouse(1, HookRecord.WmLButtonDown, 5, 5, injected: true, extra: 0);
        Assert.Equal(FilterVerdict.Injected, f.Classify(other));
        f.RecordOtherTools = true;
        Assert.Equal(FilterVerdict.Record, f.Classify(other));
        // our own playback is never recorded, not even with the option on
        Assert.Equal(FilterVerdict.OwnPlayback, f.Classify(HookRecord.Mouse(1, HookRecord.WmLButtonUp, 5, 5, injected: true, extra: Sig.Value)));
    }

    [Fact]
    public void M1_029_Stop_on_mouse_move_reacts_only_to_real_input()
    {
        var f = Filter();
        var moved = 0;
        f.UserMovedMouse += () => moved++;
        f.Classify(HookRecord.Mouse(1, HookRecord.WmMouseMove, 5, 5, injected: true, extra: Sig.Nonce));
        f.Classify(HookRecord.Mouse(2, HookRecord.WmMouseMove, 6, 5, injected: true, extra: 0));
        Assert.Equal(0, moved);
        f.Classify(HookRecord.Mouse(3, HookRecord.WmMouseMove, 7, 5));
        Assert.Equal(1, moved);
    }

    [Fact]
    public void M1_029_Own_hotkeys_never_recorded()
    {
        // F10 starts recording: its release arrives while recording; F12 pressed while recording; Ctrl held around F9.
        var f = Filter(0x78, 0x79, 0x7B);
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Desktop);
        var events = new[]
        {
            HookRecord.Key(1, 0x79, 0x44, false),
            HookRecord.Key(2, 0x41, 0x1E, true),
            HookRecord.Key(3, 0x7B, 0x58, true),
            HookRecord.Key(4, 0x7B, 0x58, true),
            HookRecord.Key(5, 0x7B, 0x58, false),
            HookRecord.Key(6, 0x41, 0x1E, false),
            HookRecord.Key(7, 0x78, 0x43, true),
            HookRecord.Key(8, 0x78, 0x43, false),
        };
        foreach (var e in events)
        {
            if (f.Classify(e) == FilterVerdict.Record)
            {
                r.AddHook(e);
            }
        }

        Assert.Equal([(0x41, true), (0x41, false)], r.Actions.Cast<KeyAction>().Select(k => (k.Vk, k.Down)));
    }

    [Fact]
    public void M1_008_AltGr_fake_ctrl_dropped_only_by_scan_bit()
    {
        var f = Filter();
        Assert.Equal(FilterVerdict.FakeAltGrCtrl, f.Classify(HookRecord.Key(1, 0xA2, 0x21D, true)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(1, 0xA5, 0x38, true, extended: true)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(2, 0x41, 0x1E, true)));
        Assert.Equal(FilterVerdict.FakeAltGrCtrl, f.Classify(HookRecord.Key(3, 0xA2, 0x21D, false)));
        // a real left Ctrl pressed right after AltGr is kept (no time-gap heuristics)
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(3, 0xA2, 0x1D, true)));
    }

    [Fact]
    public void M1_009_Autorepeat_dropped_and_physical_state_tracked()
    {
        var f = Filter();
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(1, 0xA0, 0x2A, true)));
        Assert.True(f.IsPhysicallyDown(0xA0));
        Assert.Equal(FilterVerdict.AutoRepeat, f.Classify(HookRecord.Key(2, 0xA0, 0x2A, true)));
        Assert.Equal(FilterVerdict.Record, f.Classify(HookRecord.Key(3, 0xA0, 0x2A, false)));
        Assert.False(f.IsPhysicallyDown(0xA0));
        // injected input never changes the physical state
        f.RecordOtherTools = true;
        f.Classify(HookRecord.Key(4, 0xA1, 0x36, true, injected: true));
        Assert.False(f.IsPhysicallyDown(0xA1));
    }

    [Fact]
    public void M1_009_Recorder_keeps_vk_scan_extended_and_mouse_data()
    {
        var r = new Recorder(F, 1000, Layout, MouseRecordMode.Desktop);
        r.AddHook(HookRecord.Key(1000 + F, 0x2E, 0x53, true, extended: true));       // Delete (E0 53)
        r.AddHook(HookRecord.Key(1000 + F, 0x90, 0x45, true));                       // NumLock, not extended
        r.AddHook(HookRecord.Key(1000 + F, 0xA1, 0x36, true));                       // right Shift, not extended
        r.AddHook(HookRecord.Mouse(1000 + (2 * F), HookRecord.WmMouseWheel, 10, 10, mouseData: -30 << 16));
        r.AddHook(HookRecord.Mouse(1000 + (2 * F), HookRecord.WmXButtonDown, 10, 10, mouseData: 2 << 16));
        r.AddHook(HookRecord.Mouse(1000 + (2 * F), HookRecord.WmMouseMove, 1919, 1079));
        var del = (KeyAction)r.Actions[0];
        Assert.Equal((0x2E, 0x53, true, 1_000_000L), (del.Vk, del.ScanCode, del.Extended, del.TimeUs));
        Assert.False(((KeyAction)r.Actions[1]).Extended);
        Assert.False(((KeyAction)r.Actions[2]).Extended);
        Assert.Equal(-30, ((WheelAction)r.Actions[3]).Delta);
        Assert.Equal(MouseButton.X2, ((MouseButtonAction)r.Actions[4]).Button);
        Assert.Equal((1919, 1079), (((MouseMoveAction)r.Actions[5]).Target.X, ((MouseMoveAction)r.Actions[5]).Target.Y));
    }

    [Fact]
    public void M1_027_8000_per_second_sum_kept()
    {
        var rng = new Random(42);
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Game);
        long sx = 0, sy = 0;
        var step = F / 8000;
        for (var i = 0; i < 8000; i++)
        {
            var dx = rng.Next(-40, 41);
            var dy = rng.Next(-40, 41);
            sx += dx;
            sy += dy;
            r.AddRaw(i * step, dx, dy, absolute: false, virtualDesktop: false);
        }

        r.Finish(F);
        var deltas = r.Actions.Cast<MouseDeltaAction>().ToList();
        Assert.Equal(sx, deltas.Sum(d => (long)d.Dx));
        Assert.Equal(sy, deltas.Sum(d => (long)d.Dy));
        Assert.InRange(deltas.Count, 900, 1002);
        for (var i = 1; i < deltas.Count; i++)
        {
            Assert.True(deltas[i].TimeUs - deltas[i - 1].TimeUs >= 1000, "steps are at least 1 ms apart");
        }
    }

    [Fact]
    public void M1_007_Absolute_raw_reports_become_deltas()
    {
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Game);
        r.AddRaw(0, 0, 0, absolute: true, virtualDesktop: true);
        r.AddRaw(F / 100, 65535, 65535, absolute: true, virtualDesktop: true);
        r.Finish(F);
        var deltas = r.Actions.Cast<MouseDeltaAction>().ToList();
        Assert.Equal((1919L, 1079L), (deltas.Sum(d => (long)d.Dx), deltas.Sum(d => (long)d.Dy)));
    }

    [Fact]
    public void M1_007_Game_mode_ignores_hook_moves_and_flushes_before_a_click()
    {
        var r = new Recorder(F, 0, Layout, MouseRecordMode.Game);
        r.AddRaw(0, 3, 4, false, false);
        r.AddRaw(10, 1, 1, false, false); // pending inside the 1 ms window
        r.AddHook(HookRecord.Mouse(20, HookRecord.WmMouseMove, 50, 50));
        r.AddHook(HookRecord.Mouse(30, HookRecord.WmLButtonDown, 50, 50));
        Assert.Equal(["delta", "delta", "button"], r.Actions.Select(a => a is MouseDeltaAction ? "delta" : "button"));
        Assert.Equal(1, ((MouseDeltaAction)r.Actions[1]).Dx);
    }
}
