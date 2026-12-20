using System.Runtime.InteropServices;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Platform.Input;
using Xunit;

namespace ReTasked.Platform.Tests;

/// <summary>Real SendInput: numpad digits recorded with NumLock on are accepted for playback and arrive as digits.
/// NumLock is switched on for the test and put back as it was; the digits are blocked by the capture hook.</summary>
public sealed partial class NumpadReplayTests
{
    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int vk);

    private static bool NumLockOn() => (GetKeyState(0x90) & 1) != 0;

    private static void ToggleNumLock(SendInputSink sink)
    {
        Assert.Equal(2, sink.Send([InputEvent.Key(0x90, 0x45, true, true), InputEvent.Key(0x90, 0x45, true, false)]));
        Thread.Sleep(50);
    }

    [Fact]
    public void M2_029_Numpad_digits_recorded_with_NumLock_on_replay_as_digits()
    {
        // As the recorder stores them: VK_NUMPAD1..5 with the non-extended numpad scan codes.
        (int Vk, int Scan)[] digits = [(0x61, 0x4F), (0x62, 0x50), (0x63, 0x51), (0x64, 0x4B), (0x65, 0x4C)];
        var actions = digits.SelectMany(d => new MacroAction[] { new KeyAction(0, d.Vk, d.Scan, false, true), new KeyAction(10_000, d.Vk, d.Scan, false, false) }).ToList();
        Assert.True(SendInputSink.KeysMatchLayout(actions, KeyState.ForegroundWindow()));

        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        var wasOn = NumLockOn();
        if (!wasOn)
        {
            ToggleNumLock(sink);
        }

        try
        {
            Assert.True(NumLockOn(), "NumLock could not be switched on for the test.");
            using var capture = new InputCapture();
            Assert.Equal(2, sink.Send([InputEvent.Key(0x87, 0x76, false, true), InputEvent.Key(0x87, 0x76, false, false)]));
            Assert.True(capture.WaitFor(2), "The capture hook did not see the canary; no more input is sent.");
            Thread.Sleep(20);
            capture.Clear();
            var events = actions.Cast<KeyAction>().Select(k => InputEvent.Key(k.Vk, k.ScanCode, k.Extended, k.Down)).ToArray();
            Assert.Equal(events.Length, sink.Send(events));
            Assert.True(capture.WaitFor(events.Length));
            var downs = capture.Events.Where(c => c.Extra == sig.Value && c.Message == 0x100).Select(c => c.Vk).ToList();
            Assert.Equal([0x61, 0x62, 0x63, 0x64, 0x65], downs);
        }
        finally
        {
            if (!wasOn && NumLockOn())
            {
                ToggleNumLock(sink);
            }
        }

        Assert.Equal(wasOn, NumLockOn());
    }
}
