using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Platform.Input;
using Xunit;

namespace ReTasked.Platform.Tests;

/// <summary>T3 tests: real SendInput, captured and blocked by <see cref="InputCapture"/> so nothing reaches the desktop.</summary>
public sealed class RealInputTests
{
    private const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;

    /// <summary>(vk, scan, extended, layout-independent vk): every key of a Polish programmer keyboard (US layout + AltGr, ISO 102nd key).</summary>
    private static readonly (int Vk, int Scan, bool Ext, bool FixedVk)[] Keyboard = BuildKeyboard();

    private static (int, int, bool, bool)[] BuildKeyboard()
    {
        var keys = new List<(int, int, bool, bool)> { (0x1B, 0x01, false, true) };
        int[] fScans = [0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x57, 0x58];
        keys.AddRange(fScans.Select((s, i) => (0x70 + i, s, false, true)));
        keys.Add((0xC0, 0x29, false, false)); // grave / tilde
        keys.AddRange("1234567890".Select((c, i) => ((int)c, 0x02 + i, false, false)));
        keys.AddRange([(0xBD, 0x0C, false, false), (0xBB, 0x0D, false, false), (0x08, 0x0E, false, true), (0x09, 0x0F, false, true)]);
        keys.AddRange("QWERTYUIOP".Select((c, i) => ((int)c, 0x10 + i, false, false)));
        keys.AddRange([(0xDB, 0x1A, false, false), (0xDD, 0x1B, false, false), (0xDC, 0x2B, false, false), (0x14, 0x3A, false, true)]); // [ ] backslash/pipe, CapsLock
        keys.AddRange("ASDFGHJKL".Select((c, i) => ((int)c, 0x1E + i, false, false)));
        keys.AddRange([(0xBA, 0x27, false, false), (0xDE, 0x28, false, false), (0x0D, 0x1C, false, true), (0xA0, 0x2A, false, true), (0xE2, 0x56, false, false)]);
        keys.AddRange("ZXCVBNM".Select((c, i) => ((int)c, 0x2C + i, false, false)));
        keys.AddRange([(0xBC, 0x33, false, false), (0xBE, 0x34, false, false), (0xBF, 0x35, false, false), (0xA1, 0x36, false, true)]);
        keys.AddRange([(0xA2, 0x1D, false, true), (0x5B, 0x5B, true, true), (0xA4, 0x38, false, true), (0x20, 0x39, false, true), (0xA5, 0x38, true, true), (0x5C, 0x5C, true, true), (0x5D, 0x5D, true, true), (0xA3, 0x1D, true, true)]);
        keys.AddRange([(0x2C, 0x37, true, true), (0x91, 0x46, false, true), (0x2D, 0x52, true, true), (0x24, 0x47, true, true), (0x21, 0x49, true, true), (0x2E, 0x53, true, true), (0x23, 0x4F, true, true), (0x22, 0x51, true, true)]);
        keys.AddRange([(0x26, 0x48, true, true), (0x25, 0x4B, true, true), (0x28, 0x50, true, true), (0x27, 0x4D, true, true)]);
        keys.AddRange([(0x6F, 0x35, true, true), (0x6A, 0x37, false, true), (0x6D, 0x4A, false, true), (0x6B, 0x4E, false, true), (0x0D, 0x1C, true, true)]); // numpad / * - + Enter
        int[] numScans = [0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49, 0x53]; // numpad 0-9 and . (VK depends on NumLock)
        keys.AddRange(numScans.Select(s => (0, s, false, false)));
        return [.. keys];
    }

    [Fact]
    public void M1_009_Every_key_of_a_Polish_programmer_keyboard_replays()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Canary(sink, capture);

        var sent = new List<InputEvent>();
        foreach (var (vk, scan, ext, _) in Keyboard)
        {
            sent.Add(InputEvent.Key(vk == 0 ? 0x60 : vk, scan, ext, true));
            sent.Add(InputEvent.Key(vk == 0 ? 0x60 : vk, scan, ext, false));
        }

        // Win combos and left/right modifier chords
        sent.AddRange(Chord((0x5B, 0x5B, true), (0x52, 0x13, false)));   // LWin+R
        sent.AddRange(Chord((0x5C, 0x5C, true), (0x52, 0x13, false)));   // RWin+R
        sent.AddRange(Chord((0xA3, 0x1D, true), (0xA1, 0x36, false), (0x41, 0x1E, false))); // RCtrl+RShift+A
        SendChecked(sink, capture, sent);

        var got = capture.Events.Where(c => c.Keyboard && c.Extra == sig.Value).ToList();
        Assert.Equal(sent.Count, got.Count);
        var fixedVks = Keyboard.Where(k => k.FixedVk).Select(k => (k.Scan, k.Ext)).ToHashSet();
        // Record what the hook saw with the real recorder: the recorded key must equal the replayed one.
        var recorder = new Recorder(10_000_000, 0, new ReTasked.Core.Mapping.MonitorLayout([new MonitorInfo("m", new PixelRect(0, 0, 100, 100), 96, true)]), MouseRecordMode.Desktop);
        foreach (var c in got)
        {
            recorder.AddHook(new HookRecord(HookKind.Key, 0, c.Message, c.Vk, c.Scan, c.Flags, c.Extra, 0, 0, 0, 0));
        }

        var recorded = recorder.Actions.Cast<KeyAction>().ToList();
        for (var i = 0; i < sent.Count; i++)
        {
            var s = sent[i];
            var c = got[i];
            Assert.Equal((s.Scan, s.Extended, s.Down), (recorded[i].ScanCode, recorded[i].Extended, recorded[i].Down));
            Assert.Equal(c.Message is WmKeyDown or WmSysKeyDown, s.Down);
            Assert.NotEqual(0, c.Vk);
            if (fixedVks.Contains((s.Scan, s.Extended)) && s.Vk != 0x0D)
            {
                Assert.Equal(s.Vk, c.Vk);
            }
        }
    }

    [Fact]
    public void M1_009_Pause_and_NumLock_are_sent_by_virtual_key()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Canary(sink, capture);
        SendChecked(sink, capture, [InputEvent.Key(0x13, 0x45, false, true), InputEvent.Key(0x13, 0x45, false, false), InputEvent.Key(0x90, 0x45, true, true), InputEvent.Key(0x90, 0x45, true, false)]);
        var got = capture.Events.Where(c => c.Extra == sig.Value).Select(c => c.Vk).ToList();
        Assert.Equal([0x13, 0x13, 0x90, 0x90], got);
        Assert.Equal(0u, sink.ToInput(InputEvent.Key(0x13, 0x45, false, true)).Ki.DwFlags & 0x8);
        Assert.Equal(0x8u, sink.ToInput(InputEvent.Key(0x41, 0x1E, false, true)).Ki.DwFlags & 0x8);
    }

    [Fact]
    public void M1_008_AltGr_sends_right_Alt_only_no_phantom_Ctrl()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Canary(sink, capture);
        var polish = "AESLZXCNO".Select(c => (vk: (int)c, scan: MapScan(c))).ToList();
        var events = new List<InputEvent>();
        foreach (var (vk, scan) in polish)
        {
            events.AddRange(Chord((0xA5, 0x38, true), (vk, scan, false)));
        }

        SendChecked(sink, capture, events);
        var ours = capture.Events.Where(c => c.Keyboard && c.Extra == sig.Value).ToList();
        Assert.Equal(events.Count, ours.Count);
        Assert.DoesNotContain(ours, c => c.Vk is 0xA2 or 0x11); // we never send a Ctrl for AltGr
        Assert.All(ours.Where(c => c.Vk == 0xA5), c => Assert.Equal((0x38, 0x01), (c.Scan & 0xFF, c.Flags & 0x01)));
        // A fake left Ctrl generated by Windows for an AltGr layout (scan 0x21D) is recognised and dropped by the recording filter.
        var filter = new HookEventFilter(sig) { RecordOtherTools = true };
        foreach (var fake in capture.Events.Where(c => c.Keyboard && c.Vk == 0xA2 && c.Extra != sig.Value))
        {
            Assert.Equal(FilterVerdict.FakeAltGrCtrl, filter.Classify(new HookRecord(HookKind.Key, 0, fake.Message, fake.Vk, fake.Scan, fake.Flags, fake.Extra, 0, 0, 0, 0)));
        }
    }

    [Fact]
    public void M1_035_Wheel_raw_signed_delta_and_drag_with_three_buttons()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Canary(sink, capture);
        var events = new List<InputEvent> { InputEvent.Wheel(15, false), InputEvent.Wheel(-7, true), InputEvent.Wheel(-240, false) };
        foreach (var b in new[] { MouseButton.Left, MouseButton.Right, MouseButton.Middle })
        {
            events.Add(InputEvent.MoveAbsolute(30000, 30000));
            events.Add(InputEvent.MouseButton(b, true));
            events.Add(InputEvent.MoveRelative(25, -10)); // Game-mode drag
            events.Add(InputEvent.MoveAbsolute(32000, 31000)); // Desktop drag
            events.Add(InputEvent.MouseButton(b, false));
        }

        SendChecked(sink, capture, events);
        var ours = capture.Events.Where(c => !c.Keyboard && (uint)c.Extra == sig.Nonce).ToList();
        var wheels = ours.Where(c => c.Message is 0x020A or 0x020E).ToList();
        Assert.Equal([15, -7, -240], wheels.Select(c => c.MouseData >> 16));
        Assert.Equal([0x020A, 0x020E, 0x020A], wheels.Select(c => c.Message));
        int[] buttonMessages = [0x201, 0x202, 0x204, 0x205, 0x207, 0x208];
        Assert.Equal(buttonMessages, ours.Where(c => c.Message != 0x200 && c.Message is not (0x20A or 0x20E)).Select(c => c.Message));
    }

    [Fact]
    public void M1_029_Own_playback_seen_by_our_hook_carries_the_signature()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture(); // installed first: called after the hook under test, still blocks
        using var hooks = new HookThread();
        var filter = new HookEventFilter(sig);
        var verdicts = new List<FilterVerdict>();
        var gate = new Lock();
        hooks.Handler = r =>
        {
            var v = filter.Classify(r);
            if (r.IsInjected)
            {
                // real input of the person at the computer may arrive too; only injected events are ours to judge
                lock (gate)
                {
                    verdicts.Add(v);
                }
            }
        };
        Assert.True(hooks.Start(TimeSpan.FromSeconds(5)));
        Canary(sink, capture);
        SendChecked(sink, capture, [InputEvent.Key(0x41, 0x1E, false, true), InputEvent.Key(0x41, 0x1E, false, false), InputEvent.MoveRelative(3, 3), InputEvent.MouseButton(MouseButton.Left, true), InputEvent.MouseButton(MouseButton.Left, false)]);
        var until = Environment.TickCount64 + 2000;
        while (Environment.TickCount64 < until)
        {
            lock (gate)
            {
                if (verdicts.Count >= 7)
                {
                    break;
                }
            }

            Thread.Sleep(5);
        }

        lock (gate)
        {
            Assert.Equal(7, verdicts.Count); // canary down/up + 5 events (the hook under test sees the canary too)
            Assert.All(verdicts, v => Assert.Equal(FilterVerdict.OwnPlayback, v));
        }
    }

    private static IEnumerable<InputEvent> Chord(params (int Vk, int Scan, bool Ext)[] keys)
    {
        foreach (var k in keys)
        {
            yield return InputEvent.Key(k.Vk, k.Scan, k.Ext, true);
        }

        foreach (var k in keys.Reverse())
        {
            yield return InputEvent.Key(k.Vk, k.Scan, k.Ext, false);
        }
    }

    private static int MapScan(char c) => c switch
    {
        'A' => 0x1E, 'E' => 0x12, 'S' => 0x1F, 'L' => 0x26, 'Z' => 0x2C, 'X' => 0x2D, 'C' => 0x2E, 'N' => 0x31, _ => 0x18,
    };

    /// <summary>A harmless F24 press first: nothing else is sent unless the capture provably blocks injected input.</summary>
    private static void Canary(SendInputSink sink, InputCapture capture)
    {
        Assert.Equal(2, sink.Send([InputEvent.Key(0x87, 0x76, false, true), InputEvent.Key(0x87, 0x76, false, false)]));
        Assert.True(capture.WaitFor(2), "The capture hook did not see the canary; no more input is sent.");
        Thread.Sleep(20);
        capture.Clear();
    }

    /// <summary>Sends in batches of at most 16 and stops at the first batch the capture did not fully see.</summary>
    private static void SendChecked(SendInputSink sink, InputCapture capture, IReadOnlyList<InputEvent> events)
    {
        for (var i = 0; i < events.Count; i += HeldInputSet.MaxBatch)
        {
            var batch = events.Skip(i).Take(HeldInputSet.MaxBatch).ToArray();
            var before = capture.Count;
            Assert.Equal(batch.Length, sink.Send(batch));
            Assert.True(capture.WaitFor(before + batch.Length), $"batch {i / HeldInputSet.MaxBatch} was not fully captured");
        }
    }
}
