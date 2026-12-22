using System.Runtime.InteropServices;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Platform.Input;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Shell;
using ReTasked.Platform.Timing;
using Xunit;

namespace ReTasked.Platform.Tests;

/// <summary>Window positions with real windows of this process. Input goes through the real SendInput and is blocked by the capture hook.</summary>
public sealed partial class WindowSourceTests
{
    /// <summary>SS_NOTIFY: without it a STATIC window lets every click through to the window below.</summary>
    private const uint SsNotify = 0x100;

    /// <summary>The desktop as playback sees it; WindowList leaves out windows of the own process, so the test adds its window.</summary>
    private sealed class WithOwnWindow(Win32WindowSource real, nint own) : IWindowSource
    {
        public IReadOnlyList<WindowIdentity> Visible() => [.. real.Visible(), real.Identify(own)!];

        public WindowIdentity? Identify(nint handle) => real.Identify(handle);

        public WindowView? View(nint handle) => real.View(handle);

        public bool Reaches(nint handle, PixelPoint point) => real.Reaches(handle, point);

        public bool ReachesCursor(nint handle) => real.ReachesCursor(handle);

        public bool InFront(nint handle) => real.InFront(handle);
    }

    private static void OnWindow(Action<nint> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            // A topmost tool window with a title bar and a Polish title.
            var hwnd = CreateWindowExW(0x8 | 0x80 | 0x08000000, "STATIC", "ReTasked za\u017C\u00F3\u0142\u0107", 0x80000000 | 0x10000000 | 0x00C00000 | SsNotify, 60, 80, 420, 320, 0, 0, 0, 0);
            try
            {
                Assert.NotEqual(0, hwnd);
                test(hwnd);
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                DestroyWindow(hwnd);
            }
        });
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    [Fact]
    public void M2_056_A_real_window_is_identified_and_measured_inside_its_frame() => OnWindow(hwnd =>
    {
        var source = new Win32WindowSource();
        var id = source.Identify(hwnd)!;
        Assert.Equal("ReTasked za\u017C\u00F3\u0142\u0107", id.Title);
        Assert.Equal("STATIC", id.ClassName, ignoreCase: true);
        Assert.EndsWith(".exe", id.Process, StringComparison.OrdinalIgnoreCase);
        var before = source.View(hwnd)!;
        Assert.InRange(before.Origin.Y - 80, 10, 120); // below the title bar
        Assert.InRange(before.Width, 300, 420);
        Assert.True(MoveWindow(hwnd, 160, 280, 420, 320, true));
        var after = source.View(hwnd)!;
        Assert.Equal((before.Origin.X + 100, before.Origin.Y + 200), (after.Origin.X, after.Origin.Y));
        Assert.False(after.Minimised);
        ShowWindow(hwnd, 7); // SW_SHOWMINNOACTIVE
        Assert.True(source.View(hwnd)!.Minimised);
        DestroyWindow(hwnd);
        Assert.Null(source.View(hwnd));
        Assert.Null(source.Identify(hwnd));
    });

    [Fact]
    public void M2_057_Reaches_tells_a_covered_place_from_a_free_one() => OnWindow(hwnd =>
    {
        var source = new Win32WindowSource();
        var o = source.View(hwnd)!.Origin;
        Assert.True(source.Reaches(hwnd, new PixelPoint(o.X + 20, o.Y + 20)));
        var title = new PixelPoint(o.X + 60, o.Y - 12);
        Assert.True(source.Reaches(hwnd, title)); // the title bar belongs to the window...
        var over = CreateWindowExW(0x8 | 0x80 | 0x08000000, "STATIC", "over", 0x80000000 | 0x10000000 | SsNotify, title.X - 20, title.Y - 20, 40, 40, 0, 0, 0, 0);
        Assert.False(source.Reaches(hwnd, title)); // ...until something is over it
        DestroyWindow(over);
        Assert.False(source.InFront(hwnd)); // it was created without being activated
        var cover = CreateWindowExW(0x8 | 0x80 | 0x08000000, "STATIC", "cover", 0x80000000 | 0x10000000 | SsNotify, o.X + 100, o.Y + 100, 80, 80, 0, 0, 0, 0);
        try
        {
            Assert.False(source.Reaches(hwnd, new PixelPoint(o.X + 120, o.Y + 120)));
            Assert.True(source.Reaches(hwnd, new PixelPoint(o.X + 20, o.Y + 20)));
        }
        finally
        {
            DestroyWindow(cover);
        }

        // An overlay that lets clicks through (layered and transparent, as game overlays are) covers nothing.
        var overlay = CreateWindowExW(0x8 | 0x80 | 0x08000000 | 0x80000 | 0x20, "STATIC", "overlay", 0x80000000 | 0x10000000 | SsNotify, o.X + 100, o.Y + 100, 80, 80, 0, 0, 0, 0);
        try
        {
            Assert.True(SetLayeredWindowAttributes(overlay, 0, 200, 2));
            Assert.True(source.Reaches(hwnd, new PixelPoint(o.X + 120, o.Y + 120)));
        }
        finally
        {
            DestroyWindow(overlay);
        }

        var owned = CreateWindowExW(0x8 | 0x80 | 0x08000000, "STATIC", "dialog", 0x80000000 | 0x10000000 | SsNotify, o.X + 100, o.Y + 100, 80, 80, hwnd, 0, 0, 0);
        try
        {
            Assert.True(source.Reaches(hwnd, new PixelPoint(o.X + 120, o.Y + 120))); // a dialog of the window itself
        }
        finally
        {
            DestroyWindow(owned);
        }
    });

    [Fact]
    public void M2_057_Real_input_goes_to_the_same_place_of_a_window_after_it_moved() => OnWindow(hwnd =>
    {
        var source = new WithOwnWindow(new Win32WindowSource(), hwnd);
        var layout = Win32MonitorSource.Current();
        var recorder = WindowRecorder.Start(source, hwnd, layout)!;
        var origin = source.View(hwnd)!.Origin;
        var down = recorder.Target(0, origin.X + 33, origin.Y + 44, MouseButton.Left, true);
        var up = recorder.Target(1, origin.X + 33, origin.Y + 44, MouseButton.Left, false);
        MacroAction[] actions = [new MouseButtonAction(0, MouseButton.Left, true, down), new MouseButtonAction(20_000, MouseButton.Left, false, up)];

        Assert.True(MoveWindow(hwnd, 200, 240, 420, 320, true));
        var (mapper, problem, _) = WindowMapper.Find(WindowMapper.WindowsOf(actions), 0, source);
        Assert.Null(problem);
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        Assert.Equal(2, sink.Send([InputEvent.Key(0x87, 0x76, false, true), InputEvent.Key(0x87, 0x76, false, false)]));
        Assert.True(capture.WaitFor(2), "The capture hook did not see the canary; no more input is sent.");
        Thread.Sleep(20);
        capture.Clear();
        using var stop = new StopFlag();
        using var waiter = new HighResWaiter(stop);
        var result = new PlaybackEngine(QpcClock.Instance, waiter, sink, stop, new HeldInputSet(), NoPhysicalKeys.Instance).Run(
            actions,
            new ActionTranslator(a =>
            {
                var p = mapper!.Map(a, layout);
                return AbsoluteMapper.ToSendInput(p.X, p.Y, layout.VirtualDesktop);
            }, false),
            new PlaybackOptions());
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.True(capture.WaitFor(4));
        var now = source.View(hwnd)!.Origin;
        Assert.Equal((origin.X + 140, origin.Y + 160), (now.X, now.Y));
        var moves = capture.Events.Where(e => (uint)e.Extra == sig.Nonce && e.Message == 0x200).ToList();
        Assert.Equal(2, moves.Count);
        Assert.All(moves, m => Assert.Equal((now.X + 33, now.Y + 44), (m.X, m.Y)));
    });

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveWindow(nint hwnd, int x, int y, int w, int h, [MarshalAs(UnmanagedType.Bool)] bool repaint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int command);
}
