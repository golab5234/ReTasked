using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using Xunit;

namespace ReTasked.Core.Tests.Playback;

public sealed class PauseReleaseTests
{
    private const int VkA = 0x41, VkB = 0x42, VkLControl = 0xA2;

    private static KeyAction Key(long ms, int vk, bool down) => new(ms * 1000, vk, vk & 0x7F, false, down);

    private sealed class Pause : IPauseSource
    {
        public int Checks { get; set; } = -1;

        public string? PauseReason() => Checks-- > 0 ? "Secure desktop" : null;
    }

    [Fact]
    public void M2_024_A_release_refused_during_a_pause_is_retried_when_playback_resumes()
    {
        var rig = new Rig();
        var pause = new Pause();
        rig.Engine.Pauses = pause;
        rig.Waiter.OnWait = i =>
        {
            if (i == 1)
            {
                pause.Checks = 3;
                rig.Sink.AcceptLimit = rig.Sink.Events.Count; // the release at the pause is refused once (a window with higher privileges)
            }
        };
        var result = rig.Run([Key(0, VkA, true), Key(100, VkB, true), Key(110, VkB, false), Key(1000, VkA, false)]);
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        var ev = rig.Sink.Events.Select(e => (e.Vk, e.Down)).ToList();
        Assert.True(ev.IndexOf((VkA, false)) < ev.IndexOf((VkB, true)), string.Join(" ", ev));
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M2_024_A_modifier_held_before_a_lock_is_not_pressed_again_by_the_final_release()
    {
        var sig = new InputSignature(0x1234_5678);
        var physical = new HookEventFilter(sig);
        // The user pressed Ctrl, then the input desktop switched (Win+L, UAC, sleep): the hook never saw the release.
        physical.Classify(HookRecord.Key(1, VkLControl, 0x1D, down: true));
        var clock = new FakeClock();
        using var stop = new StopFlag();
        var sink = new TrackingSink();
        var held = new HeldInputSet();
        var pause = new Pause();
        var engine = new PlaybackEngine(clock, new FakeWaiter(clock, stop) { OnWait = i => { if (i == 0) { pause.Checks = 2; } } }, sink, stop, held, physical)
        {
            Pauses = pause,
        };
        var result = engine.Run([Key(0, VkB, true), Key(10, VkB, false), Key(20, VkLControl, true), Key(30, VkA, true)], Rig.Desktop, new PlaybackOptions());
        Assert.Equal(PlaybackOutcome.Completed, result.Outcome);
        Assert.True(sink.NothingHeld, string.Join(" ", sink.Events.Select(e => (e.Vk, e.Down))));
    }
}
