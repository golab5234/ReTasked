using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

public sealed class ChordRecordingTests
{
    private const long F = 10_000_000;
    private const int VkLControl = 0xA2, VkR = 0x52, VkA = 0x41, VkF2 = 0x71;
    private static readonly MonitorLayout Layout = new([new MonitorInfo("M", new PixelRect(0, 0, 1920, 1080), 96, true)]);

    private static long Ms(long ms) => ms * F / 1000;

    /// <summary>The recording pipeline without the privacy gate: filter, then recorder; a chord that fires is excluded like the session does.</summary>
    private static (HookEventFilter Filter, Recorder Recorder) Pipeline(HotkeySettings settings)
    {
        var filter = new HookEventFilter(new InputSignature(0x1234_5678)) { OwnHotkeyVks = settings.Vks, OwnChords = settings.Chords };
        return (filter, new Recorder(F, 0, Layout, MouseRecordMode.Desktop));
    }

    private static void Feed(HookEventFilter filter, Recorder recorder, long ms, int vk, bool down)
    {
        var r = HookRecord.Key(Ms(ms), vk, vk & 0x7F, down);
        var held = filter.PhysicalModifierKeys();
        if (filter.Classify(r) == FilterVerdict.Record)
        {
            recorder.AddHook(r);
        }
        else if (down && held.Count > 0)
        {
            recorder.ExcludeChord(Ms(ms), held);
        }
    }

    [Fact]
    public void M2_044_Modifiers_of_a_shortcut_never_reach_the_recording_and_the_bare_letter_does()
    {
        var settings = HotkeySettings.Default.With(HotkeyCommand.Record, new Hotkey(VkR, HotkeyModifiers.Control));
        var (filter, recorder) = Pipeline(settings);
        // Ctrl+R started the recording; Ctrl is still down and released after the start.
        filter.Classify(HookRecord.Key(0, VkLControl, 0x1D, true));
        recorder.ExcludeChord(Ms(1), filter.PhysicalModifierKeys());
        Feed(filter, recorder, 50, VkLControl, false);
        // A bare R and an A are recorded.
        Feed(filter, recorder, 100, VkR, true);
        Feed(filter, recorder, 110, VkR, false);
        Feed(filter, recorder, 200, VkA, true);
        Feed(filter, recorder, 210, VkA, false);
        // Ctrl+Shift+F2 (a bar command) in the middle: neither Ctrl nor F2 is recorded.
        Feed(filter, recorder, 300, VkLControl, true);
        Feed(filter, recorder, 305, 0xA0, true);
        Feed(filter, recorder, 310, VkF2, true);
        Feed(filter, recorder, 320, VkF2, false);
        Feed(filter, recorder, 330, 0xA0, false);
        Feed(filter, recorder, 340, VkLControl, false);
        // Ctrl+R ends it: the Ctrl press at the end is not recorded either.
        Feed(filter, recorder, 400, VkLControl, true);
        Feed(filter, recorder, 410, VkR, true);
        recorder.ExcludeChord(Ms(411), filter.PhysicalModifierKeys());
        var keys = recorder.Snapshot().OfType<KeyAction>().Select(k => (k.Vk, k.Down)).ToList();
        Assert.Equal([(VkR, true), (VkR, false), (VkA, true), (VkA, false)], keys);
    }

    [Fact]
    public void M2_044_A_modifier_used_on_its_own_is_still_recorded()
    {
        var (filter, recorder) = Pipeline(HotkeySettings.Default);
        Feed(filter, recorder, 0, VkLControl, true);
        Feed(filter, recorder, 10, VkA, true);
        Feed(filter, recorder, 20, VkA, false);
        Feed(filter, recorder, 30, VkLControl, false);
        Assert.Equal(4, recorder.Snapshot().Count());
    }
}
