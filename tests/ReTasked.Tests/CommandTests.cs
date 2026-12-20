using System.Runtime.CompilerServices;
using ReTasked.Core.Safety;
using ReTasked.Input;
using ReTasked.Platform.Input;
using Xunit;

namespace ReTasked.Tests;

public class CommandTests
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Command")]
    private static extern void Command(MacroSession session, HotkeyCommand command);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lastCommand")]
    private static extern ref long[] LastCommand(MacroSession session);

    [Fact]
    public void M2_020_Capturing_play_selects_F9_instead_of_starting_playback()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        int captured = 0;
        session.CaptureShortcut = vk => captured = vk;
        session.Changed += (_, _, _) => Assert.Fail("Playback command escaped capture");
        Command(session, HotkeyCommand.Play);
        Assert.Equal(0x78, captured);
    }

    [Fact]
    public void M2_021_Two_sources_report_one_play_command_per_press()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        int calls = 0;
        session.Changed += (_, key, _) =>
        {
            if (key == "State.NothingToPlay")
            {
                Interlocked.Increment(ref calls);
            }
        };
        const int rounds = 20000;
        using var barrier = new Barrier(2, _ => LastCommand(session)[(int)HotkeyCommand.Play] = Environment.TickCount64 - 1000);
        void Report()
        {
            for (int i = 0; i < rounds; i++)
            {
                barrier.SignalAndWait();
                Command(session, HotkeyCommand.Play);
            }
        }

        var other = new Thread(Report);
        other.Start();
        Report();
        other.Join();
        Assert.Equal(rounds, calls);
    }
}
