using ReTasked.Core.Recording;
using ReTasked.Input;
using ReTasked.Platform.Input;
using Xunit;

namespace ReTasked.Tests;

/// <summary>The session's command handling, driven with hook records (the hooks themselves are not installed).</summary>
public sealed class SessionTests
{
    [Fact]
    public void M2_023_Holding_the_record_key_asks_only_once()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        var asked = 0;
        session.BeforeRecording = () =>
        {
            asked++;
            return false;
        };
        var vk = session.Hotkeys.Record!.Value.Vk;
        session.OnHook(HookRecord.Key(1, vk, 0x44, down: true));
        Thread.Sleep(400); // longer than the 300 ms debounce: autorepeat keeps sending key downs while the key is held
        session.OnHook(HookRecord.Key(2, vk, 0x44, down: true));
        Thread.Sleep(400);
        session.OnHook(HookRecord.Key(3, vk, 0x44, down: true));
        Assert.Equal(1, asked);
        session.OnHook(HookRecord.Key(4, vk, 0x44, down: false));
        Thread.Sleep(400);
        session.OnHook(HookRecord.Key(5, vk, 0x44, down: true));
        Assert.Equal(2, asked);
    }
}
