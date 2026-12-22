using System.Diagnostics;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using ReTasked.Platform.Input;
using ReTasked.Platform.Safety;
using ReTasked.Platform.Timing;
using Xunit;

namespace ReTasked.Platform.Tests;

public sealed class SafetyTests
{
    private static readonly PixelRect[] Monitors = [new(0, 0, 1920, 1080)];

    [Fact]
    public void M1_004_Hung_ui_dead_hook_stop_through_poller_and_registered_hotkey()
    {
        // No hook is installed and the "UI thread" is blocked for the whole test.
        using var uiBlocked = new ManualResetEventSlim();
        var ui = new Thread(() => uiBlocked.Wait()) { IsBackground = true };
        ui.Start();

        // Layer 1: the key-state poller on its own thread.
        var stopDown = false;
        using var poller = new SafetyPoller(cursor: () => (500, 500), keyDown: vk => vk == Hotkey.VkF12 && Volatile.Read(ref stopDown));
        using var stop = new StopFlag();
        poller.Start();
        poller.Arm(stop);
        Thread.Sleep(50);
        Assert.False(stop.IsSet);
        Volatile.Write(ref stopDown, true);
        Assert.True(stop.Event.WaitOne(500), "the poller layer stopped playback");
        Assert.Equal("Emergency stop key", stop.Reason);

        // Layer 2: RegisterHotKey on its own window thread.
        using var stop2 = new StopFlag();
        using var registrar = new HotkeyRegistrar();
        Assert.True(registrar.Start(TimeSpan.FromSeconds(5)));
        registrar.Pressed += c =>
        {
            if (c == HotkeyCommand.EmergencyStop)
            {
                stop2.Request(StopMode.Immediately, "hotkey");
            }
        };
        registrar.Apply(new HotkeySettings(null, null, new Hotkey(0x86, HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift)));
        Assert.True(registrar.Results.Single().Registered);
        registrar.SimulatePress(HotkeyCommand.EmergencyStop);
        Assert.True(stop2.Event.WaitOne(1000), "the RegisterHotKey layer stopped playback");
        uiBlocked.Set();
    }

    [Fact]
    public void M1_004_Ui_watchdog_stops_playback_when_the_ui_stops_answering()
    {
        using var poller = new SafetyPoller(cursor: () => (500, 500), keyDown: _ => false) { WatchUi = true };
        using var stop = new StopFlag();
        poller.Arm(stop);
        poller.Tick();
        Assert.False(stop.IsSet);
        poller.LastUiHeartbeat = Stopwatch.GetTimestamp() - (6 * Stopwatch.Frequency);

        poller.Tick();
        Assert.True(stop.IsSet);
    }

    [Fact]
    public void M1_005_Corner_failsafe_independent_of_hooks_and_switchable()
    {
        (int, int)? cursor = (960, 540);
        using var poller = new SafetyPoller(cursor: () => cursor, keyDown: _ => false) { Monitors = Monitors };
        using var stop = new StopFlag();
        poller.Arm(stop);
        poller.Tick();
        Assert.False(stop.IsSet);

        poller.CornerEnabled = false;
        cursor = (0, 0);
        poller.Tick();
        Assert.False(stop.IsSet); // switched off: playback goes on

        poller.CornerEnabled = true;
        poller.Tick();
        Assert.True(stop.IsSet);
        Assert.Equal("Mouse in a screen corner", stop.Reason);

        // disarmed (no playback) = no stop
        using var idle = new StopFlag();
        poller.Disarm();
        poller.Tick();
        Assert.False(idle.IsSet);
    }

    [Fact]
    public void M1_019_Unregister_before_register_and_reregister_after_explorer_restart()
    {
        var combo = new Hotkey(0x85, HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift);
        var settings = new HotkeySettings(combo, null, null);
        using var registrar = new HotkeyRegistrar();
        Assert.True(registrar.Start(TimeSpan.FromSeconds(5)));
        Assert.True(registrar.Apply(settings).Single().Registered);
        Assert.True(registrar.Apply(settings).Single().Registered); // applying again replaces, never adds or fails

        using (var other = new HotkeyRegistrar())
        {
            Assert.True(other.Start(TimeSpan.FromSeconds(5)));
            var conflict = other.Apply(settings).Single();
            Assert.False(conflict.Registered); // the shortcut is taken (by us): reported, not thrown
            Assert.NotEqual(0, conflict.Error);
        }

        Platform.Native.User32.PostMessageW(registrar.Hwnd, Platform.Shell.NotifyIcon.TaskbarCreatedMessage, 0, 0);
        var until = Environment.TickCount64 + 2000;
        while (registrar.ReRegistrations == 0 && Environment.TickCount64 < until)
        {
            Thread.Sleep(5);
        }

        Assert.Equal(1, registrar.ReRegistrations);
        Assert.True(registrar.Results.Single().Registered);
        registrar.Dispose();

        using var after = new HotkeyRegistrar();
        Assert.True(after.Start(TimeSpan.FromSeconds(5)));
        Assert.True(after.Apply(settings).Single().Registered); // released on exit
    }

    [Fact]
    public void M1_019_F12_registration_failure_is_a_warning_with_a_hint()
    {
        using var registrar = new HotkeyRegistrar();
        Assert.True(registrar.Start(TimeSpan.FromSeconds(5)));
        var result = registrar.Apply(new HotkeySettings(null, null, new Hotkey(Hotkey.VkF12))).Single();
        // F12 is reserved for the debugger: whatever Windows answers, nothing throws and a failure names the probable user
        Assert.True(result.Registered || result.ProbableUser is not null);
        Assert.False(registrar.Apply(new HotkeySettings(new Hotkey('G', HotkeyModifiers.Win), null, null)).Single().Registered);
    }

    [Fact]
    public void M1_006_Silently_removed_hook_is_reinstalled_on_the_same_thread_no_loop_when_elevated()
    {
        var sig = InputSignature.NewSession();
        var sink = new SendInputSink(sig);
        using var capture = new InputCapture();
        using var hooks = new HookThread();
        Assert.True(hooks.Start(TimeSpan.FromSeconds(5)));
        var thread = hooks.ThreadId;
        Send(sink, capture);
        Assert.True(WaitHook(hooks, Stopwatch.GetTimestamp() - Stopwatch.Frequency));

        // A callback that overran LowLevelHooksTimeout (1100 ms sleep) is removed by Windows without notice. Windows does not time out
        // our own injected input, so the removal is reproduced exactly: unhooked on the hook thread, the handle kept.
        hooks.SimulateSilentRemoval();
        Thread.Sleep(100);
        var afterStall = Stopwatch.GetTimestamp();
        Send(sink, capture);
        Assert.False(WaitHook(hooks, afterStall), "the hook was removed and sees nothing");

        // Raw Input saw activity, the hook stayed silent, the foreground is not elevated: the guard reinstalls.
        using var guard = new HookGuard(hooks, () => (Stopwatch.GetTimestamp(), 0L), () => false);
        Assert.True(guard.Check());
        Assert.Equal(thread, hooks.ThreadId);
        Assert.Equal(2, hooks.Installs);
        var afterReinstall = Stopwatch.GetTimestamp();
        Send(sink, capture);
        Assert.True(WaitHook(hooks, afterReinstall), "the reinstalled hook sees input again");

        // With an elevated foreground window there is no reinstall at all.
        using var elevated = new HookGuard(hooks, () => (Stopwatch.GetTimestamp(), 0L), () => true);
        Assert.False(elevated.Check());
    }

    [Fact]
    public void M1_031_Session_probe_reads_the_desktop_and_integrity()
    {
        var own = SessionGuard.IntegrityOf(Environment.ProcessId);
        Assert.True(own is IntegrityLevel.Medium or IntegrityLevel.High, $"own integrity {own}");
        var guard = new SessionGuard();
        guard.Refresh();
        Assert.False(guard.State.ScreenSaver);
        Assert.False(guard.State.StickyKeysDialog);
        Assert.Equal(guard.State.PauseKey(), guard.PauseReason());
    }

    [Fact]
    public void M1_032_Keep_awake_request_set_and_cleared()
    {
        using var k = new KeepAwake();
        k.Acquire();
        Assert.True(k.IsHeld);
        k.Release();
        Assert.False(k.IsHeld);
    }

    [Fact]
    public void M2_060_A_Windows_without_the_timer_flag_still_leaves_efficiency_mode()
    {
        const uint ExecutionSpeed = 1, IgnoreTimer = 4;
        var calls = new List<(uint Control, uint State)>();
        Assert.True(PowerThrottling.OptOut((control, state) =>
        {
            calls.Add((control, state));
            return (control & IgnoreTimer) == 0; // Windows 10 refuses a mask with a flag it does not know
        }));
        Assert.Equal([(ExecutionSpeed | IgnoreTimer, 0u), (ExecutionSpeed, 0u)], calls);

        calls.Clear();
        Assert.True(PowerThrottling.OptOut((control, state) =>
        {
            calls.Add((control, state));
            return true;
        }));
        Assert.Equal([(ExecutionSpeed | IgnoreTimer, 0u)], calls);
    }

    [Fact]
    public void M1_036_EcoQos_on_our_process_is_detected_and_explained()
    {
        try
        {
            Assert.True(PowerThrottling.ForceEcoQos());
            if (PowerThrottling.Read() is not { } forced)
            {
                // Windows before 11 sets the state but does not report it: nothing is claimed, and opting out still works.
                Assert.True(Environment.OSVersion.Version.Build < 22000, "Windows 11 reports the state.");
                Assert.False(PowerThrottling.CanRead);
                Assert.False(PowerThrottling.IsEcoQos());
                Assert.True(PowerThrottling.OptOut());
                return;
            }

            Assert.Equal((1u, 1u), forced);
            Assert.True(PowerThrottling.IsEcoQos());
            Assert.Contains(PowerThrottling.Check(), l => l.Contains("Efficiency mode", StringComparison.Ordinal));
            Assert.True(PowerThrottling.OptOut());
            Assert.False(PowerThrottling.IsEcoQos());
        }
        finally
        {
            Assert.True(PowerThrottling.Restore());
        }
    }

    [Fact]
    public void M1_002_High_resolution_waiter_is_never_early_and_wakes_on_stop()
    {
        using var stop = new StopFlag();
        using var waiter = new HighResWaiter(stop);
        var f = Stopwatch.Frequency;
        for (var i = 0; i < 50; i++)
        {
            var due = Stopwatch.GetTimestamp() + (f * 3 / 1000);
            Assert.True(waiter.WaitUntil(due));
            Assert.True(Stopwatch.GetTimestamp() >= due);
        }

        var start = Stopwatch.GetTimestamp();
        var stopper = new Thread(() =>
        {
            Thread.Sleep(30);
            stop.Request(StopMode.Immediately, "test");
        });
        stopper.Start();
        Assert.False(waiter.WaitUntil(start + (f * 5)));
        Assert.True(Stopwatch.GetTimestamp() - start < f / 2, "the stop event woke the timer wait");
    }

    private static void Send(SendInputSink sink, InputCapture capture)
    {
        var before = capture.Count;
        Assert.Equal(2, sink.Send([InputEvent.Key(0x87, 0x76, false, true), InputEvent.Key(0x87, 0x76, false, false)]));
        Assert.True(capture.WaitFor(before + 2, 3000));
    }

    private static bool WaitHook(HookThread hooks, long after)
    {
        var until = Environment.TickCount64 + 500;
        while (Environment.TickCount64 < until)
        {
            if (hooks.LastKeyboardQpc > after)
            {
                return true;
            }

            Thread.Sleep(5);
        }

        return false;
    }
}
