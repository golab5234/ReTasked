using System.Diagnostics;
using System.Runtime.InteropServices;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using ReTasked.Input;
using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;
using Xunit;

namespace ReTasked.Tests;

/// <summary>The rules of window positions in the running session: without the right window nothing starts.</summary>
public sealed partial class WindowSessionTests
{
    /// <summary>The real windows plus one of this process (the list of the program leaves its own windows out).</summary>
    private sealed class WithOwnWindow(nint own) : IWindowSource
    {
        private readonly Win32WindowSource _real = new();

        public IReadOnlyList<WindowIdentity> Visible() => _real.Identify(own) is { } id ? [id] : [];

        public WindowIdentity? Identify(nint handle) => _real.Identify(handle);

        public WindowView? View(nint handle) => _real.View(handle);

        public bool Reaches(nint handle, PixelPoint point) => _real.Reaches(handle, point);

        public bool ReachesCursor(nint handle) => _real.ReachesCursor(handle);

        public bool InFront(nint handle) => _real.InFront(handle);
    }

    /// <summary>A topmost window of this process with its own message loop that counts the clicks it gets.</summary>
    private sealed partial class ClickWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new();
        private uint _threadId;

        public ClickWindow()
        {
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
            _ready.Wait();
        }

        public nint Handle { get; private set; }

        public List<(int X, int Y)> Clicks { get; } = [];

        public void Dispose()
        {
            PostThreadMessageW(_threadId, 0x12, 0, 0);
            _thread.Join(5000);
            _ready.Dispose();
        }

        private void Run()
        {
            _threadId = GetCurrentThreadId();
            Handle = CreateWindowExW(0x8 | 0x80, "STATIC", "ReTasked click target", 0x80000000 | 0x10000000 | 0x00C00000 | 0x100, 80, 80, 420, 320, 0, 0, 0, 0);
            _ready.Set();
            while (GetMessageW(out var m, 0, 0, 0) > 0)
            {
                if (m.Hwnd == Handle && m.Message is 0x201 or 0x203)
                {
                    lock (Clicks)
                    {
                        Clicks.Add(((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF)));
                    }
                }

                DispatchMessageW(in m);
            }

            DestroyWindow(Handle);
        }
    }

    [Fact]
    public void M2_057_The_whole_session_clicks_the_same_place_of_a_real_window_wherever_it_is_and_stops_when_it_closes()
    {
        using var hooks = new HookThread();
        var target = new ClickWindow();
        try
        {
            using var session = new MacroSession(hooks) { Windows = new WithOwnWindow(target.Handle) };
            string? key = null;
            session.Changed += (_, k, _) => key = k;
            var id = new Win32WindowSource().Identify(target.Handle)!;
            var view = new Win32WindowSource().View(target.Handle)!;
            var window = new WindowRef(id.Title, id.ClassName, id.Process, view.Width, view.Height, 96);
            var at = MouseTarget.ForWindow(new WindowPoint(window, 37, 53));
            var click = new Macro { Actions = { new MouseButtonAction(0, MouseButton.Left, true, at), new MouseButtonAction(20_000, MouseButton.Left, false, at) } };
            foreach (var (x, y) in new[] { (80, 80), (300, 200) })
            {
                Assert.True(MoveWindow(target.Handle, x, y, 420, 320, true));
                Assert.True(session.PlayLibrary(click, session.StopTicket));
                Assert.True(SpinWait.SpinUntil(() => session.Mode == SessionMode.Idle, 10_000));
                Assert.Equal("State.Done", key);
            }

            SpinWait.SpinUntil(() => target.Clicks.Count >= 2, 2000);
            Assert.Equal([(37, 53), (37, 53)], target.Clicks);

            // Keys before any click: playback brings the window to the front and waits for it, so they are not refused.
            var keys = new Macro { Actions = { new KeyAction(0, 0x87, 0x76, false, true), new KeyAction(20_000, 0x87, 0x76, false, false), new MouseMoveAction(30_000, at), new WheelAction(40_000, 0, false) } };
            Assert.True(session.PlayLibrary(keys, session.StopTicket));
            Assert.True(SpinWait.SpinUntil(() => session.Mode == SessionMode.Idle, 10_000));
            Assert.Equal("State.Done", key);

            // Closed in the middle: the message names the window and the second click is never sent.
            click.Actions.AddRange([new MouseButtonAction(1_500_000, MouseButton.Left, true, at), new MouseButtonAction(1_520_000, MouseButton.Left, false, at)]);
            Assert.True(session.PlayLibrary(click, session.StopTicket));
            Assert.True(SpinWait.SpinUntil(() => target.Clicks.Count == 3, 1200));
            Thread.Sleep(200); // the release of that click is over
            target.Dispose();
            Assert.True(SpinWait.SpinUntil(() => session.Mode == SessionMode.Idle, 10_000));
            Assert.Equal(WindowMapper.ClosedKey, key);
            Assert.Equal(3, target.Clicks.Count);
        }
        finally
        {
            target.Dispose();
        }
    }

    [Fact]
    public void M2_056_The_whole_session_records_offsets_of_a_real_window_that_moves_right_after_the_click()
    {
        using var hooks = new HookThread();
        using var target = new ClickWindow();
        using var session = new MacroSession(hooks) { Windows = new WithOwnWindow(target.Handle), TargetWindow = target.Handle, RecordInWindow = true };
        session.ToggleRecord();
        Assert.Equal(SessionMode.Recording, session.Mode);
        var corner = new Win32WindowSource().View(target.Handle)!.Origin;
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonDown, corner.X + 7, corner.Y + 9, 0));
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonUp, corner.X + 7, corner.Y + 9, 0));
        Assert.True(MoveWindow(target.Handle, 400, 300, 420, 320, true)); // before the events are stored
        corner = new Win32WindowSource().View(target.Handle)!.Origin;
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonDown, corner.X + 7, corner.Y + 9, 0));
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonUp, corner.X + 7, corner.Y + 9, 0));
        session.Stop("test");
        var recorded = session.LastMacro!.Actions.Select(a => WindowMapper.TargetOf(a)?.InWindow).ToList();
        Assert.Equal(4, recorded.Count);
        Assert.All(recorded, p => Assert.Equal((7, 9, "ReTasked click target"), (p!.X, p.Y, p.Window.Title)));
    }

    [Fact]
    public void M1_003_Closing_the_program_during_playback_releases_a_held_key()
    {
        const int F24 = 0x87;
        using var hooks = new HookThread();
        var session = new MacroSession(hooks);
        try
        {
            var hold = new Macro { Actions = { new KeyAction(0, F24, 0x76, false, true), new KeyAction(20_000_000, F24, 0x76, false, false) } };
            Assert.True(session.PlayLibrary(hold, session.StopTicket));
            Assert.True(SpinWait.SpinUntil(() => KeyState.IsDown(F24), 3000));
        }
        finally
        {
            session.Dispose();
        }

        Assert.True(SpinWait.SpinUntil(() => !KeyState.IsDown(F24), 1000));
    }

    [Fact]
    public void M2_050_Many_presses_at_the_same_moment_start_the_macro_once()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        var macro = new Macro { Actions = { new WheelAction(0, 0, false), new WheelAction(1_000_000, 0, false) } };
        var ticket = session.StopTicket;
        var started = 0;
        Parallel.For(0, 16, _ =>
        {
            if (session.PlayLibrary(macro, ticket))
            {
                Interlocked.Increment(ref started);
            }
        });
        Assert.Equal(1, started);
        session.Stop("test");
        Assert.True(SpinWait.SpinUntil(() => session.Mode == SessionMode.Idle, 5000));
    }

    [Fact]
    public void M2_057_A_button_inside_a_window_is_refused_in_a_game_mode_macro()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { Windows = new NoWindows() };
        string? key = null;
        session.Changed += (_, k, _) => key = k;
        var m = Click();
        m.Actions.Add(new MouseDeltaAction(30_000, 1, 1)); // game mode: buttons press at the cursor, wherever that is
        session.SetMacro(m, trusted: true);
        session.Play();
        Assert.Equal("State.MixedMoves", key);
        Assert.Equal(SessionMode.Idle, session.Mode);
    }

    [Fact]
    public void M2_057_A_power_warning_never_replaces_the_name_of_the_window()
    {
        var closed = new PlaybackResult(PlaybackOutcome.Failed, 0, 0, "\"Gone\" (game.exe)", null, WindowMapper.ClosedKey);
        Assert.Equal(closed.Reason, MacroSession.EndArgument(closed, ["Battery saver is on."]));
        Assert.Equal("Battery saver is on.", MacroSession.EndArgument(closed with { MessageKey = null }, ["Battery saver is on."]));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
        public uint Private;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveWindow(nint hwnd, int x, int y, int w, int h, [MarshalAs(UnmanagedType.Bool)] bool repaint);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out Msg msg, nint hwnd, uint min, uint max);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Msg msg);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    private sealed class NoWindows : IWindowSource
    {
        public IReadOnlyList<WindowIdentity> Visible() => [];

        public WindowIdentity? Identify(nint handle) => null;

        public WindowView? View(nint handle) => null;

        public bool Reaches(nint handle, PixelPoint point) => false;

        public bool ReachesCursor(nint handle) => false;

        public bool InFront(nint handle) => false;
    }

    private static Macro Click()
    {
        var at = MouseTarget.ForWindow(new WindowPoint(new WindowRef("Gone", "Game", "game.exe", 800, 600, 96), 5, 5));
        return new Macro { Actions = { new MouseButtonAction(0, MouseButton.Left, true, at), new MouseButtonAction(20_000, MouseButton.Left, false, at) } };
    }

    [Fact]
    public void M2_057_Playback_without_the_window_tells_which_one_is_missing_and_never_starts()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { Windows = new NoWindows() };
        var states = new List<(SessionMode Mode, string? Key, string? Arg)>();
        session.Changed += (m, k, a) => states.Add((m, k, a));
        session.SetMacro(Click(), trusted: true);
        states.Clear();
        session.Play();
        Assert.Equal((SessionMode.Idle, WindowMapper.MissingKey, "\"Gone\" (game.exe)"), Assert.Single(states));
        session.TargetWindow = 12345; // chosen earlier, gone now
        session.Play();
        Assert.Equal(WindowMapper.OtherKey, states[^1].Key);
        Assert.False(session.PlayLibrary(Click(), session.StopTicket)); // a macro shortcut takes the same way
        Assert.All(states, s => Assert.Equal(SessionMode.Idle, s.Mode));
    }

    [Fact]
    public void M2_057_A_foreign_macro_with_window_positions_needs_the_preview_even_when_its_window_is_open()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { Windows = new NoWindows() };
        var asked = 0;
        session.PreviewRequired += _ => asked++;
        session.SetMacro(Click(), trusted: false);
        session.Play();
        Assert.Equal(SessionMode.Idle, session.Mode);
        Assert.Equal(0, asked); // the missing window is told first; nothing was sent either way
    }

    [Fact]
    public void M2_057_Old_window_coordinates_are_refused_instead_of_played_on_the_screen()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        var states = new List<string?>();
        session.Changed += (_, k, _) => states.Add(k);
        var old = CoordinateMapper.InClient(50, 50, new MonitorInfo("A", new PixelRect(0, 0, 1920, 1080), 96, true), new PixelRect(0, 0, 800, 600));
        session.SetMacro(new Macro { Actions = { new MouseMoveAction(0, old) } }, trusted: true);
        session.Play();
        Assert.Equal("State.WindowUnknown", states[^1]);
        Assert.Equal(SessionMode.Idle, session.Mode);
    }

    [Fact]
    public void M2_056_Recording_inside_a_window_refuses_to_start_without_a_usable_window_and_in_game_mode()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { Windows = new NoWindows(), RecordInWindow = true };
        var states = new List<string?>();
        session.Changed += (_, k, _) => states.Add(k);
        session.ToggleRecord();
        Assert.Equal("State.WindowPick", states[^1]);
        session.TargetWindow = 12345;
        session.ToggleRecord();
        Assert.Equal("State.TargetGone", states[^1]);
        session.RecordMouseMode = MouseRecordMode.Game;
        session.ToggleRecord();
        Assert.Equal("State.WindowNotGame", states[^1]);
        Assert.Equal(SessionMode.Idle, session.Mode);
    }
}
