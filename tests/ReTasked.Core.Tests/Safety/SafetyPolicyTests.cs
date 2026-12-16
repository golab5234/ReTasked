using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using Xunit;

namespace ReTasked.Core.Tests.Safety;

public sealed class SafetyPolicyTests
{
    private const long F = 10_000_000;

    private static long Ms(long ms) => ms * F / 1000;

    [Fact]
    public void M1_006_Hook_removed_after_a_1100_ms_callback_stall_is_reinstalled()
    {
        var g = new HookGuardPolicy(F);
        // the hook callback slept 1100 ms: Windows removed it; Raw Input keeps reporting, the hook stays silent
        var lastHook = Ms(1000);
        Assert.False(g.ShouldReinstall(Ms(1300), Ms(1300), lastHook, foregroundElevated: false)); // silent only 300 ms
        Assert.True(g.ShouldReinstall(Ms(2100), Ms(2100), lastHook, foregroundElevated: false));
        Assert.Equal(1, g.Reinstalls);
    }

    [Fact]
    public void M1_006_No_reinstall_loop_with_an_elevated_foreground_window()
    {
        var g = new HookGuardPolicy(F);
        for (var t = 2000; t < 60_000; t += 10)
        {
            Assert.False(g.ShouldReinstall(Ms(t), Ms(t), Ms(1000), foregroundElevated: true));
        }

        // and without elevation the cooldown still prevents a loop: at most one reinstall per 2 s
        for (var t = 2000; t < 12_000; t += 10)
        {
            g.ShouldReinstall(Ms(t), Ms(t), Ms(1000), foregroundElevated: false);
        }

        Assert.InRange(g.Reinstalls, 1, 5);
    }

    [Fact]
    public void M1_006_No_reinstall_without_recent_raw_input()
    {
        var g = new HookGuardPolicy(F);
        Assert.False(g.ShouldReinstall(Ms(10_000), Ms(2000), Ms(0), false)); // nobody is typing: silence proves nothing
    }

    [Fact]
    public void M1_019_Defaults_are_F10_F9_F12_and_valid()
    {
        var d = HotkeySettings.Default;
        Assert.Equal((0x79, 0x78, 0x7B), (d.Record!.Value.Vk, d.Play!.Value.Vk, d.EmergencyStop!.Value.Vk));
        Assert.Empty(HotkeyRules.Validate(d));
        Assert.DoesNotContain(Hotkey.VkF8, d.Vks);
    }

    [Fact]
    public void M1_019_Hotkey_conflicts_reported()
    {
        var s = HotkeySettings.Default with { Play = new Hotkey(Hotkey.VkF10) };
        var problems = HotkeyRules.Validate(s);
        Assert.Contains(problems, p => p.Contains("F10", StringComparison.Ordinal) && p.Contains("Record and Play", StringComparison.Ordinal));
        Assert.Contains(HotkeyRules.Validate(s with { Record = new Hotkey('G', HotkeyModifiers.Win) }), p => p.Contains("Win", StringComparison.Ordinal));
        Assert.Contains(HotkeyRules.Validate(s with { Record = new Hotkey(Hotkey.VkLButton) }), p => p.Contains("click", StringComparison.Ordinal));
        Assert.Empty(HotkeyRules.Validate(HotkeySettings.Default with { Record = new Hotkey(Hotkey.VkLButton, HotkeyModifiers.Control) }));
        Assert.Equal("Steam (screenshot) and browser developer tools", HotkeyRules.ProbableUser(new Hotkey(Hotkey.VkF12)));
        Assert.Equal("AMD Adrenalin", HotkeyRules.ProbableUser(new Hotkey('S', HotkeyModifiers.Control | HotkeyModifiers.Shift)));
        Assert.Null(HotkeyRules.ProbableUser(new Hotkey(Hotkey.VkF10)));
    }

    [Fact]
    public void M1_019_Disabling_the_keyboard_stop_keeps_the_corner_failsafe()
    {
        var s = HotkeySettings.Default with { EmergencyStop = null, CornerFailsafe = false };
        Assert.True(s.EffectiveCornerFailsafe);
        Assert.False((HotkeySettings.Default with { CornerFailsafe = false }).EffectiveCornerFailsafe);
    }

    [Fact]
    public void M1_005_Corner_failsafe_only_in_a_real_corner()
    {
        // two monitors side by side, the right one higher and taller (negative origin)
        PixelRect[] mons = [new(0, 0, 1920, 1080), new(1920, -360, 2560, 1440)];
        Assert.True(CornerRule.InCorner(0, 0, mons));
        Assert.True(CornerRule.InCorner(1, 1079, mons));
        Assert.True(CornerRule.InCorner(4479, -360, mons));
        Assert.True(CornerRule.InCorner(4479, 1079, mons));
        Assert.False(CornerRule.InCorner(1919, 0, mons)); // the edge to the right monitor: the cursor can go on
        Assert.True(CornerRule.InCorner(1920, -360, mons));
        Assert.False(CornerRule.InCorner(960, 540, mons));
        Assert.False(CornerRule.InCorner(5, 0, mons));
    }

    [Fact]
    public void M1_031_Session_states_pause_with_a_message()
    {
        Assert.Null(default(SessionState).PauseReason());
        Assert.Contains("secure desktop", new SessionState(true, false, false, false, false, false).PauseReason(), StringComparison.Ordinal);
        Assert.Contains("screen saver", new SessionState(false, true, false, false, false, false).PauseReason(), StringComparison.Ordinal);
        Assert.Contains("remote desktop", new SessionState(false, false, true, false, false, false).PauseReason(), StringComparison.Ordinal);
        Assert.Contains("virtual desktop", new SessionState(false, false, false, true, false, false).PauseReason(), StringComparison.Ordinal);
        Assert.Contains("Sticky Keys", new SessionState(false, false, false, false, true, false).PauseReason(), StringComparison.Ordinal);
        Assert.Contains("administrator", new SessionState(true, true, true, true, true, true).PauseReason(), StringComparison.Ordinal);
        Assert.Equal("Pause.Elevated", new SessionState(true, true, true, true, true, true).PauseKey());
        Assert.Equal("Pause.StickyKeys", new SessionState(false, false, false, false, true, false).PauseKey());
        Assert.Null(default(SessionState).PauseKey());
    }

    [Fact]
    public void M1_031_Elevated_or_unreadable_foreground_counts_as_higher()
    {
        Assert.True(IntegrityLevel.IsHigher(IntegrityLevel.Medium, IntegrityLevel.High));
        Assert.True(IntegrityLevel.IsHigher(IntegrityLevel.Medium, null));
        Assert.False(IntegrityLevel.IsHigher(IntegrityLevel.Medium, IntegrityLevel.Medium));
        Assert.False(IntegrityLevel.IsHigher(IntegrityLevel.High, IntegrityLevel.Medium));
    }

    [Fact]
    public void M1_036_Low_priority_and_EcoQoS_are_explained()
    {
        Assert.Empty(ThrottleReport.Explain(ThrottleReport.NormalPriorityClass, ecoQos: false));
        Assert.Contains(ThrottleReport.Explain(ThrottleReport.IdlePriorityClass, false), l => l.Contains("ProBalance", StringComparison.Ordinal));
        Assert.Contains(ThrottleReport.Explain(ThrottleReport.NormalPriorityClass, true), l => l.Contains("Efficiency mode", StringComparison.Ordinal));
        Assert.Equal(2, ThrottleReport.Explain(ThrottleReport.BelowNormalPriorityClass, true).Count);
    }

    [Fact]
    public void M1_004_Ui_watchdog_detects_a_hung_ui_thread()
    {
        var w = new UiWatchdogPolicy(F);
        Assert.False(w.IsHung(Ms(4000), 0));
        Assert.True(w.IsHung(Ms(5001), 0));
    }
}
