using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

public sealed class PrivacyGateTests
{
    private const int VkA = 0x41;
    private const int VkB = 0x42;
    private const int VkShift = 0x10;

    private readonly List<HookRecord> _out = [];
    private readonly List<KeyboardPause> _pauses = [];

    private PrivacyGate NewGate(long start = 0)
    {
        // frequency 1000: one tick = 1 ms; hold 150 ms, answer timeout 1000 ms
        var g = new PrivacyGate(1000, start) { HookOut = _out.Add, PauseChanged = _pauses.Add };
        return g;
    }

    private static HookRecord Down(long t, int vk) => HookRecord.Key(t, vk, 0x1E, down: true);

    private static HookRecord Up(long t, int vk) => HookRecord.Key(t, vk, 0x1E, down: false);

    private List<int> CommittedKeyVks() => [.. _out.Where(r => r.Kind == HookKind.Key).Select(r => r.IsKeyDown ? r.Vk : -r.Vk)];

    [Fact]
    public void M1_018_First_key_after_a_click_waits_for_fresh_focus_evidence()
    {
        var g = NewGate();
        var requested = 0;
        g.RequestFocusCheck = generation => requested = generation;
        g.Classified(5, FocusClass.Normal, 1);
        g.AddHook(HookRecord.Mouse(1000, HookRecord.WmLButtonDown, 1, 1), 1000);
        g.AddHook(Down(1020, VkA), 1020);
        g.AddHook(Up(1040, VkA), 1040);
        g.Pump(1300);
        Assert.Empty(CommittedKeyVks());
        Assert.Equal(2, requested);
        g.Classified(1400, FocusClass.Password, requested);
        g.Finish(1500);
        Assert.Empty(CommittedKeyVks());
        Assert.Equal(KeyboardPause.PasswordField, g.CurrentPause);
    }

    [Fact]
    public void M1_018_A_normal_answer_after_a_click_keeps_the_first_key()
    {
        var g = NewGate();
        g.Classified(5, FocusClass.Normal, 1);
        g.AddHook(HookRecord.Mouse(1000, HookRecord.WmLButtonDown, 1, 1), 1000);
        g.AddHook(Down(1020, VkA), 1020);
        g.AddHook(Up(1040, VkA), 1040);
        g.Classified(1400, FocusClass.Normal, 2);
        g.Finish(1500);
        Assert.Equal([VkA, -VkA], CommittedKeyVks());
    }

    [Fact]
    public void M1_018_Normal_field_keys_commit_after_hold_in_order()
    {
        var g = NewGate();
        g.Classified(5, FocusClass.Normal, 1);
        g.AddHook(Down(10, VkA), 10);
        g.AddHook(HookRecord.Mouse(20, HookRecord.WmMouseMove, 5, 5), 20);
        g.AddHook(Up(30, VkA), 30);
        Assert.Empty(_out); // still inside the 150 ms hold
        g.Pump(200);
        Assert.Equal(3, _out.Count);
        Assert.Equal([10L, 20L, 30L], _out.Select(r => r.Qpc));
    }

    [Fact]
    public void M1_018_Keys_in_password_field_are_never_committed()
    {
        var g = NewGate();
        g.Classified(5, FocusClass.Password, 1);
        foreach (var t in new long[] { 10, 20, 30 })
        {
            g.AddHook(Down(t, VkA), t);
            g.AddHook(Up(t + 5, VkA), t + 5);
        }

        g.Finish(1000);
        Assert.Empty(_out);
        Assert.Equal(KeyboardPause.PasswordField, g.CurrentPause);
        Assert.Contains(KeyboardPause.PasswordField, _pauses);
    }

    [Fact]
    public void M1_018_Race_key_before_focus_event_is_discarded()
    {
        var g = NewGate();
        g.Classified(1, FocusClass.Normal, 1);
        g.AddHook(Down(1000, VkA), 1000); // typed into the password field before UIA reported the focus change
        g.AddHook(Up(1010, VkA), 1010);
        var gen = g.FocusChanged(1040);
        g.AddHook(Down(1050, VkB), 1050);
        g.Classified(1080, FocusClass.Password, gen);
        g.Finish(5000);
        Assert.Empty(CommittedKeyVks());
    }

    [Fact]
    public void M1_018_No_answer_is_fail_closed()
    {
        var g = NewGate();
        g.AddHook(Down(100, VkA), 100);
        g.AddHook(Up(110, VkA), 110);
        g.Pump(1200); // no classification within 1000 ms
        Assert.Empty(_out);
        Assert.Equal(KeyboardPause.NoAnswer, g.CurrentPause);
        g.AddHook(Down(1300, VkB), 1300);
        g.Finish(3000);
        Assert.Empty(_out);
    }

    [Fact]
    public void M1_018_Unresolved_at_finish_is_discarded()
    {
        var g = NewGate();
        g.AddHook(Down(100, VkA), 100);
        g.Finish(200);
        Assert.Empty(_out);
    }

    [Fact]
    public void M1_018_Release_of_kept_press_is_kept_so_nothing_stays_held()
    {
        var g = NewGate();
        g.Classified(1, FocusClass.Normal, 1);
        g.AddHook(Down(10, VkShift), 10);
        g.Pump(500); // Shift press committed
        var gen = g.FocusChanged(600);
        g.Classified(610, FocusClass.Password, gen);
        g.AddHook(Down(700, VkA), 700);
        g.AddHook(Up(710, VkA), 710);
        g.AddHook(Up(720, VkShift), 720);
        g.Finish(2000);
        Assert.Equal([VkShift, -VkShift], CommittedKeyVks());
    }

    [Fact]
    public void M1_018_Release_of_dropped_press_is_dropped_after_leaving_the_field()
    {
        var g = NewGate();
        var gen = g.FocusChanged(0);
        g.Classified(5, FocusClass.Password, gen);
        g.AddHook(Down(10, VkA), 10);
        gen = g.FocusChanged(20);
        g.Classified(30, FocusClass.Normal, gen);
        g.AddHook(Up(40, VkA), 40);
        g.Finish(1000);
        Assert.Empty(CommittedKeyVks());
    }

    [Fact]
    public void M1_018_Stale_normal_answer_does_not_open_the_gate()
    {
        var g = NewGate();
        g.Classified(1, FocusClass.Normal, 1);
        var first = g.FocusChanged(100);
        var second = g.FocusChanged(110);
        g.Classified(120, FocusClass.Normal, first); // answer for the field that already lost focus
        Assert.True(g.IsPending);
        g.AddHook(Down(130, VkA), 130);
        g.Classified(140, FocusClass.Password, second);
        g.Finish(1000);
        Assert.Empty(CommittedKeyVks());
    }

    [Fact]
    public void M1_018_Clicks_only_drops_keys_and_moves_keeps_clicks()
    {
        var g = NewGate();
        g.Classified(1, FocusClass.Normal, 1);
        g.ClicksOnly = true;
        g.AddHook(Down(10, VkA), 10);
        g.AddHook(HookRecord.Mouse(20, HookRecord.WmMouseMove, 1, 1), 20);
        g.AddHook(HookRecord.Mouse(30, HookRecord.WmLButtonDown, 1, 1), 30);
        g.AddRaw(35, 3, 4, false, false, 35);
        g.Finish(1000);
        Assert.Single(_out);
        Assert.Equal(HookRecord.WmLButtonDown, _out[0].Message);
    }

    [Fact]
    public void M1_018_User_pause_drops_keys_until_resumed()
    {
        var g = NewGate();
        g.Classified(1, FocusClass.Normal, 1);
        g.ToggleUserPause(5);
        g.AddHook(Down(10, VkA), 10);
        g.AddHook(Up(20, VkA), 20);
        Assert.Equal(KeyboardPause.UserPaused, g.CurrentPause);
        g.ToggleUserPause(30);
        g.AddHook(Down(40, VkB), 40);
        g.AddHook(Up(50, VkB), 50);
        g.Finish(1000);
        Assert.Equal([VkB, -VkB], CommittedKeyVks());
        Assert.Equal([KeyboardPause.UserPaused, KeyboardPause.None], _pauses.Skip(_pauses.IndexOf(KeyboardPause.UserPaused)));
    }

    [Fact]
    public void M1_018_Mouse_waits_with_keys_so_order_is_kept()
    {
        var raws = new List<long>();
        var g = NewGate();
        g.RawOut = (q, _, _, _, _) => raws.Add(q);
        g.AddRaw(10, 1, 0, false, false, 10); // pending at start
        g.Pump(100);
        Assert.Empty(raws);
        g.Classified(120, FocusClass.Normal, 1);
        g.Pump(400);
        Assert.Equal([10L], raws);
    }
}
