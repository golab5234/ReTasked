using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using Xunit;
using ReTasked.Core.Tests.Format;

namespace ReTasked.Core.Tests.Playback;

public sealed class PlaybackEngineTests
{
    private static KeyAction Key(long ms, int vk, bool down) => new(ms * 1000, vk, vk & 0x7F, false, down);

    private static List<MacroAction> TwoKeys() => [Key(0, 0x41, true), Key(10, 0x41, false), Key(20, 0x42, true), Key(30, 0x42, false)];

    [Fact]
    public void M1_030_Stop_modes_immediately_ends_inside_the_iteration()
    {
        var rig = new Rig();
        rig.Waiter.OnWait = i => { if (i == 1) { rig.Stop.Request(StopMode.Immediately, "user"); } };
        var result = rig.Run(TwoKeys(), new PlaybackOptions { Loops = 5 });
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.Equal(0, result.Iterations);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_030_Stop_modes_finish_iteration_completes_the_current_one()
    {
        var rig = new Rig();
        rig.Waiter.OnWait = i => { if (i == 5) { rig.Stop.Request(StopMode.FinishIteration, "user"); } };
        var result = rig.Run(TwoKeys(), new PlaybackOptions { Loops = 5 });
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.Equal(2, result.Iterations);
        Assert.Equal(8, rig.Sink.Events.Count);
    }

    [Fact]
    public void M1_030_Immediate_request_wins_over_finish_iteration()
    {
        using var stop = new StopFlag();
        stop.Request(StopMode.FinishIteration, "a");
        Assert.False(stop.IsSet);
        stop.Request(StopMode.Immediately, "b");
        Assert.True(stop.IsSet);
        Assert.True(stop.Event.WaitOne(0));
        stop.Request(StopMode.FinishIteration, "c");
        Assert.Equal("b", stop.Reason);
    }

    [Theory]
    [InlineData(AfterFinishAction.Shutdown, true, PlaybackOutcome.Completed, true)]
    [InlineData(AfterFinishAction.Shutdown, false, PlaybackOutcome.Completed, false)]
    [InlineData(AfterFinishAction.Sleep, true, PlaybackOutcome.Failed, false)]
    [InlineData(AfterFinishAction.Lock, true, PlaybackOutcome.Stopped, false)]
    [InlineData(AfterFinishAction.SignOut, true, PlaybackOutcome.Blocked, false)]
    [InlineData(AfterFinishAction.Shutdown, true, PlaybackOutcome.LimitReached, false)]
    [InlineData(AfterFinishAction.None, true, PlaybackOutcome.Completed, false)]
    public void M1_030_After_finish_only_with_consent_and_never_after_an_error(AfterFinishAction action, bool consent, PlaybackOutcome outcome, bool expected) =>
        Assert.Equal(expected, AfterFinishPolicy.ShouldRun(action, consent, outcome));

    [Fact]
    public void M1_029_Own_hotkeys_never_replayed()
    {
        var actions = new List<MacroAction> { Key(0, 0x79, true), Key(5, 0x79, false), Key(10, 0x41, true), Key(20, 0x41, false), Key(30, 0x7B, true), Key(40, 0x7B, false) };
        var rig = new Rig();
        rig.Run(actions, new PlaybackOptions { OwnHotkeyVks = new HashSet<int> { 0x78, 0x79, 0x7B } });
        Assert.Equal([0x41, 0x41], rig.Sink.Events.Select(e => e.Vk));
    }

    [Fact]
    public void M1_004_Stop_key_probe_between_events_stops_playback()
    {
        var polls = 0;
        var rig = new Rig();
        rig.Engine.StopKeyProbe = () => ++polls >= 3;
        var result = rig.Run(TwoKeys(), new PlaybackOptions { Loops = 0 });
        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
        Assert.Equal("Stop key", result.Reason);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_031_An_existing_pause_is_handled_before_the_first_wait()
    {
        var rig = new Rig();
        var pause = new ScriptedPause { Reason = "Secure desktop", ClearAfterChecks = 1 };
        rig.Engine.Pauses = pause;
        var paused = false;
        rig.Engine.Paused = _ => paused = true;
        rig.Waiter.OnWait = _ => pause.Reason = null;
        Assert.Equal(PlaybackOutcome.Completed, rig.Run([Key(100, 65, true)]).Outcome);
        Assert.True(paused);
    }

    [Fact]
    public void M1_031_Pause_inside_a_long_delay_releases_before_the_next_action()
    {
        var rig = new Rig();
        var pause = new ScriptedPause { ClearAfterChecks = 2 };
        rig.Engine.Pauses = pause;
        var start = rig.Clock.Now;
        long released = -1;
        rig.Engine.Paused = _ => released = rig.Sink.NothingHeld ? rig.Clock.Now - start : -1;
        rig.Waiter.OnWait = i => { if (i == 1) { pause.Reason = "Secure desktop"; } };
        var result = rig.Run([Key(0, 65, true), Key(5000, 66, true)]);
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.InRange(released, 0, rig.Clock.Ms(PlaybackEngine.PausePollMs));
        Assert.Equal([(65, true), (65, false), (66, true), (66, false)], rig.Sink.Events.Select(e => (e.Vk, e.Down)));
        Assert.True(rig.SendTimes[1] > start + rig.Clock.Ms(5000));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void M1_030_Limit_interrupts_a_delay_or_pause(bool paused)
    {
        var rig = new Rig();
        var start = rig.Clock.Now;
        if (paused)
        {
            rig.Engine.Pauses = new ScriptedPause { Reason = "Secure desktop", ClearAfterChecks = 4 };
        }

        var result = rig.Run([Key(5000, 65, true)], new PlaybackOptions { MaxDurationUs = 75000 });
        Assert.Equal(PlaybackOutcome.LimitReached, result.Outcome);
        Assert.Equal(start + rig.Clock.Ms(75), rig.Clock.Now);
        Assert.Empty(rig.Sink.Events);
    }

    [Fact]
    public void M1_003_Stop_blocks_mouse_movement_and_wheel()
    {
        var rig = new Rig();
        rig.Stop.Request(StopMode.Immediately, "test");
        rig.Held.Send(rig.Sink, [InputEvent.MoveRelative(1, 2), InputEvent.MoveAbsolute(1, 2), InputEvent.Wheel(120, false)], rig.Stop);
        Assert.Empty(rig.Sink.Events);
    }

    [Fact]
    public void M1_031_Pause_releases_keys_and_resume_does_not_press_them_again()
    {
        var actions = new List<MacroAction> { Key(0, 0xA0, true), Key(10, 0x41, true), Key(20, 0x41, false), Key(30, 0xA0, false), Key(40, 0x42, true), Key(50, 0x42, false) };
        var pause = new ScriptedPause();
        var rig = new Rig();
        var log = new List<string>();
        rig.Engine.Pauses = pause;
        rig.Engine.Paused = r => log.Add("pause:" + r);
        rig.Engine.Resumed = () => log.Add("resume");
        rig.Waiter.OnWait = i => { if (i == 2) { pause.Reason = "Secure desktop"; } };
        pause.ClearAfterChecks = 4;
        var result = rig.Run(actions);

        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.Equal(["pause:Secure desktop", "resume"], log);
        var ev = rig.Sink.Events.Select(e => (e.Vk, e.Down)).ToList();
        // Shift and A were pressed, the pause released both, after resume the recorded releases are skipped (not held) and B plays.
        Assert.Equal(6, ev.Count);
        Assert.Equal([(0xA0, true), (0x41, true)], ev[..2]);
        Assert.Equal(new HashSet<(int, bool)> { (0xA0, false), (0x41, false) }, ev[2..4].ToHashSet());
        Assert.Equal([(0x42, true), (0x42, false)], ev[4..]);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_032_Keep_awake_only_during_playback_released_on_stop_error_and_finish()
    {
        var done = new Rig();
        Assert.Equal(PlaybackOutcome.Completed, done.Run(TwoKeys()).Outcome);
        Assert.Equal((1, 1), (done.KeepAwake.Acquired, done.KeepAwake.Released));

        var stopped = new Rig();
        stopped.Waiter.OnWait = _ => Assert.True(stopped.KeepAwake.Held);
        stopped.Stop.Request(StopMode.Immediately, "user");
        stopped.Run(TwoKeys());
        Assert.False(stopped.KeepAwake.Held);

        var failed = new Rig();
        failed.Sink.ThrowAt = 1;
        Assert.Equal(PlaybackOutcome.Failed, failed.Run(TwoKeys()).Outcome);
        Assert.Equal((1, 1), (failed.KeepAwake.Acquired, failed.KeepAwake.Released));
    }

    [Fact]
    public void M1_007_Game_deltas_roundtrip_save_load_play()
    {
        var macro = new Macro { Name = "game" };
        var deltas = new[] { (5, -3), (-120, 7), (0, 1), (32767, -32768) };
        for (var i = 0; i < deltas.Length; i++)
        {
            macro.Actions.Add(new MouseDeltaAction(i * 1000, deltas[i].Item1, deltas[i].Item2));
        }

        macro.Actions.Add(new MouseButtonAction(9000, MouseButton.Left, true, MouseTarget.FromScreen(1, 1, FormatTestData.Primary)));
        macro.Actions.Add(new MouseButtonAction(9500, MouseButton.Left, false, MouseTarget.FromScreen(1, 1, FormatTestData.Primary)));
        var loaded = FormatTestData.Read(FormatTestData.Write(macro));

        var read = loaded.Actions.OfType<MouseDeltaAction>().Select(d => (d.Dx, d.Dy)).ToArray();
        Assert.Equal(deltas, read);
        Assert.True(ActionTranslator.IsGameMode(loaded.Actions));

        var rig = new Rig();
        rig.Run(loaded.Actions);
        // Game mode never turns into absolute moves (Razer Synapse bug), buttons press where the cursor is.
        Assert.DoesNotContain(rig.Sink.Events, e => e.Kind == InputKind.MoveAbsolute);
        Assert.Equal(deltas, rig.Sink.Events.Where(e => e.Kind == InputKind.MoveRelative).Select(e => (e.X, e.Y)).ToArray());
    }

    [Fact]
    public void M1_007_Calibration_gain_keeps_the_movement_sum()
    {
        var cal = RelativeCalibration.FromMeasurement(sent: 100, received: 200); // the system doubled the movement
        Assert.Equal(500, cal.GainPermille);
        long sx = 0, sy = 0;
        for (var i = 0; i < 1001; i++)
        {
            var (dx, dy) = cal.Apply(1, -3);
            sx += dx;
            sy += dy;
        }

        Assert.Equal(500, sx);  // 1001 * 0.5 = 500.5, rounded once
        Assert.Equal(-1501, sy); // -3003 * 0.5 = -1501.5, the carried remainder truncates toward zero
        Assert.Equal((7, 9), new RelativeCalibration().Apply(7, 9));
    }

    [Fact]
    public void M1_035_Wheel_keeps_raw_signed_deltas_and_drag_buttons()
    {
        var mon = FormatTestData.Primary;
        var macro = new Macro();
        macro.Actions.Add(new WheelAction(0, 15, false));
        macro.Actions.Add(new WheelAction(1000, -7, true));
        macro.Actions.Add(new WheelAction(2000, -240, false));
        foreach (var (b, i) in new[] { MouseButton.Left, MouseButton.Right, MouseButton.Middle }.Select((b, i) => (b, i)))
        {
            var t = 3000 + (i * 3000);
            macro.Actions.Add(new MouseButtonAction(t, b, true, MouseTarget.FromScreen(10, 10, mon)));
            macro.Actions.Add(new MouseMoveAction(t + 1000, MouseTarget.FromScreen(300, 200, mon)));
            macro.Actions.Add(new MouseButtonAction(t + 2000, b, false, MouseTarget.FromScreen(300, 200, mon)));
        }

        var loaded = FormatTestData.Read(FormatTestData.Write(macro));
        var rig = new Rig();
        rig.Run(loaded.Actions);
        Assert.Equal([(15, false), (-7, true), (-240, false)], rig.Sink.Events.Where(e => e.Kind == InputKind.Wheel).Select(e => (e.X, e.Horizontal)));
        Assert.Equal(
            [(MouseButton.Left, true), (MouseButton.Left, false), (MouseButton.Right, true), (MouseButton.Right, false), (MouseButton.Middle, true), (MouseButton.Middle, false)],
            rig.Sink.Events.Where(e => e.Kind == InputKind.Button).Select(e => (e.Button, e.Down)));
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M1_015_Critical_unknown_action_is_never_played()
    {
        var actions = new List<MacroAction> { Key(0, 0x41, true), new UnknownAction(5, "future", [], critical: true) };
        var rig = new Rig();
        Assert.Equal(PlaybackOutcome.Failed, rig.Run(actions).Outcome);
        Assert.Empty(rig.Sink.Events);
    }

    private sealed class ScriptedPause : IPauseSource
    {
        private int _checks;

        public string? Reason { get; set; }

        public int ClearAfterChecks { get; set; }

        public string? PauseReason()
        {
            if (Reason is null)
            {
                return null;
            }

            if (++_checks > ClearAfterChecks)
            {
                Reason = null;
            }

            return Reason;
        }
    }
}
