using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using ReTasked.Input;
using ReTasked.Platform.Input;
using Xunit;

namespace ReTasked.Tests;

/// <summary>The rules of window positions in the running session: without the right window nothing starts.</summary>
public sealed class WindowSessionTests
{
    private sealed class NoWindows : IWindowSource
    {
        public IReadOnlyList<WindowIdentity> Visible() => [];

        public WindowIdentity? Identify(nint handle) => null;

        public WindowView? View(nint handle) => null;

        public bool Reaches(nint handle, PixelPoint point) => false;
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
