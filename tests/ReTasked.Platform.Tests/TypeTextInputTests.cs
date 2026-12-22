using System.Runtime.InteropServices;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;
using ReTasked.Platform.Timing;
using Xunit;

namespace ReTasked.Platform.Tests;

/// <summary>Real SendInput with typed text. The first test blocks everything in a hook; the second types into a window of its own.</summary>
public sealed partial class TypeTextInputTests
{
    private const string Sample = "Za\u017C\u00F3\u0142\u0107 g\u0119\u015Bl\u0105 ja\u017A\u0144! @#{}[] \u20AC \U0001F600";

    [Fact]
    public void M2_053_Every_character_goes_out_as_a_Unicode_packet_with_our_signature()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Assert.Equal(2, sink.Send([InputEvent.Key(0x87, 0x76, false, true), InputEvent.Key(0x87, 0x76, false, false)]));
        Assert.True(capture.WaitFor(2), "The capture hook did not see the canary; no more input is sent.");
        Thread.Sleep(20);
        capture.Clear();
        using var stop = new StopFlag();
        using (var waiter = new HighResWaiter(stop))
        {
            var engine = new PlaybackEngine(QpcClock.Instance, waiter, sink, stop, new HeldInputSet(), NoPhysicalKeys.Instance);
            var result = engine.Run([new TypeTextAction(0, Sample + "\n")], new ActionTranslator(_ => (0, 0), false), new PlaybackOptions());
            Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        }

        Assert.True(capture.WaitFor((Sample.Length + 1) * 2));
        var ours = capture.Events.Where(e => e.Extra == sig.Value).ToList();
        Assert.Equal(Sample, string.Concat(ours.Where(e => e is { Vk: 0xE7, Message: 0x100 or 0x104 }).Select(e => (char)e.Scan)));
        Assert.Equal(ours.Count(e => e.Message is 0x100 or 0x104), ours.Count(e => e.Message is 0x101 or 0x105));
        Assert.Equal(0x0D, ours[^1].Vk);
    }

    [Fact]
    public void M2_053_A_text_box_gets_exactly_the_text_whatever_the_keyboard_layout()
    {
        string? got = null;
        var front = false;
        var thread = new Thread(() =>
        {
            const uint esMultiline = 0x0004, esWantReturn = 0x1000, wsVisible = 0x10000000, wsPopup = 0x80000000;
            var edit = CreateWindowExW(0x8, "EDIT", "", wsPopup | wsVisible | esMultiline | esWantReturn, 0, 0, 300, 120, 0, 0, 0, 0);
            try
            {
                Assert.True(WindowList.BringToFront(edit));
                SetFocus(edit);
                Pump(200);
                front = GetForegroundWindow() == edit;
                if (!front)
                {
                    return; // Windows did not give the test window the keyboard: nothing is sent
                }

                using var stop = new StopFlag();
                var sink = new SendInputSink(InputSignature.NewSession());
                var playback = new Thread(() =>
                {
                    using var waiter = new HighResWaiter(stop);
                    new PlaybackEngine(QpcClock.Instance, waiter, sink, stop, new HeldInputSet(), NoPhysicalKeys.Instance)
                    {
                        StopKeyProbe = () => GetForegroundWindow() != edit, // never types into another window
                    }.Run([new TypeTextAction(0, Sample + "\nline 2")], new ActionTranslator(_ => (0, 0), false), new PlaybackOptions());
                });
                playback.Start();
                Pump(1500);
                playback.Join();
                var buffer = new char[500];
                unsafe
                {
                    fixed (char* p = buffer)
                    {
                        got = new string(p, 0, GetWindowTextW(edit, p, buffer.Length));
                    }
                }
            }
            finally
            {
                DestroyWindow(edit);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.True(front, "The test window did not get the foreground, so nothing was typed.");
        Assert.Equal(Sample + "\r\nline 2", got);
    }

    private static void Pump(int ms)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            while (PeekMessageW(out var m, 0, 0, 0, 1))
            {
                TranslateMessage(m);
                DispatchMessageW(m);
            }

            Thread.Sleep(1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint hwnd, char* text, int max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessageW(out Msg msg, nint hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Msg msg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Msg msg);
}
