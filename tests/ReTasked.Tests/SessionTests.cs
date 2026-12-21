using System.Diagnostics;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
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

    [Fact]
    public void M2_043_After_a_change_only_the_new_shortcut_acts_and_the_old_key_is_an_ordinary_key()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks) { RecordMouseMode = MouseRecordMode.Desktop };
        var asked = 0;
        session.BeforeRecording = () =>
        {
            asked++;
            return false;
        };
        var ctrlR = new Hotkey('R', HotkeyModifiers.Control);
        session.ApplyHotkeys(session.Hotkeys.With(HotkeyCommand.Record, ctrlR).With(HotkeyCommand.EmergencyStop, new Hotkey(0x7A)));
        Assert.Equal(0x7A, session.StopVk);
        Assert.Equal(" (Ctrl+R)", session.RecordHint);

        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), Hotkey.VkF10, 0x44, down: true)); // the old Record key
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), Hotkey.VkF10, 0x44, down: false));
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 'R', 0x13, down: true)); // R alone is a letter, not the shortcut
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 'R', 0x13, down: false));
        Assert.Equal(0, asked);
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 0xA2, 0x1D, down: true));
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 'R', 0x13, down: true));
        Assert.Equal(1, asked);
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 'R', 0x13, down: false));
        session.OnHook(HookRecord.Key(Stopwatch.GetTimestamp(), 0xA2, 0x1D, down: false));

        // The recording and playback filters follow: the old key is an ordinary key, only the new chord is the program's own.
        Assert.DoesNotContain(Hotkey.VkF10, session.Filter.OwnHotkeyVks);
        Assert.Contains(0x7A, session.Filter.OwnHotkeyVks);
        Assert.DoesNotContain(Hotkey.VkF12, session.Filter.OwnHotkeyVks);
        Assert.Contains(ctrlR, session.Filter.OwnChords);
        Assert.DoesNotContain('R', session.Filter.OwnHotkeyVks);
    }

    [Fact]
    public void M2_045_While_a_shortcut_is_typed_no_shortcut_acts_and_afterwards_they_act_again()
    {
        using var hooks = new HookThread();
        using var session = new MacroSession(hooks);
        var asked = 0;
        session.BeforeRecording = () =>
        {
            asked++;
            return false;
        };
        session.SuspendHotkeys(true);
        Assert.True(session.HotkeysSuspended);
        session.OnHook(HookRecord.Key(1, Hotkey.VkF10, 0x44, down: true));
        session.OnHook(HookRecord.Key(2, Hotkey.VkF10, 0x44, down: false));
        Assert.Equal(0, asked);
        session.SuspendHotkeys(false);
        Thread.Sleep(400); // the record debounce
        session.OnHook(HookRecord.Key(3, Hotkey.VkF10, 0x44, down: true));
        Assert.Equal(1, asked);
    }

    private static MacroSession Recording(HookThread hooks)
    {
        var session = new MacroSession(hooks) { RecordMouseMode = MouseRecordMode.Desktop };
        session.ToggleRecord();
        Assert.Equal(SessionMode.Recording, session.Mode);
        return session;
    }

    [Fact]
    public void M2_026_Opening_or_importing_a_macro_never_replaces_it_while_recording()
    {
        using var hooks = new HookThread();
        using var session = Recording(hooks);
        var before = session.LastMacro;
        Assert.False(session.SetMacro(new Macro { Name = "opened", Actions = { new WheelAction(0, 120, false) } }, trusted: false));
        Assert.Same(before, session.LastMacro);
        session.Stop("test");
        Assert.True(session.SetMacro(new Macro { Name = "opened" }, trusted: false));
    }

    [Fact]
    public void M2_026_The_click_that_stops_a_recording_on_the_bar_is_not_recorded()
    {
        using var hooks = new HookThread();
        using var session = Recording(hooks);
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonDown, 40, 60));
        session.OnHook(HookRecord.Mouse(Stopwatch.GetTimestamp(), HookRecord.WmLButtonUp, 40, 60));
        session.ToggleRecordFromWindow(new PixelPoint(40, 60));
        Assert.Equal(SessionMode.Idle, session.Mode);
        Assert.Empty(session.LastMacro!.Actions);
    }

    [Fact]
    public void M2_029_Numpad_digits_recorded_with_NumLock_on_pass_the_layout_check()
    {
        // With NumLock on the hook reports VK_NUMPAD0..9 and VK_DECIMAL; their scan codes map back to the navigation keys.
        int[] scans = [0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49];
        var actions = scans.SelectMany((scan, digit) => new MacroAction[] { new KeyAction(digit * 100, 0x60 + digit, scan, false, true), new KeyAction((digit * 100) + 50, 0x60 + digit, scan, false, false) }).ToList();
        actions.Add(new KeyAction(2000, 0x6E, 0x53, false, true));
        actions.Add(new KeyAction(2050, 0x6E, 0x53, false, false));
        Assert.True(SendInputSink.KeysMatchLayout(actions, 0));
        // An extended navigation key with a numpad virtual key is not a numpad key.
        Assert.False(SendInputSink.KeysMatchLayout([new KeyAction(0, 0x61, 0x4F, true, true)], 0));
    }
}
