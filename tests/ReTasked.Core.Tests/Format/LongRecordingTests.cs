using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using ReTasked.Core.Tests.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Format;

public sealed class LongRecordingTests : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void M2_028_A_recording_whose_macro_json_is_over_64_MB_opens_again()
    {
        var monitor = new MonitorInfo(@"\\.\DISPLAY2", new PixelRect(-1920, 0, 1920, 1080), 144, false);
        var macro = new Macro { Name = "Recording" };
        for (var i = 0; i < 660_000; i++)
        {
            // About 105 bytes of macro.json per move: 660,000 moves are a desktop recording of about 11 minutes at 1000 Hz.
            macro.Actions.Add(new MouseMoveAction(123_456_789L + (i * 1000L), MouseTarget.FromScreen(-1000 + (i % 900), 500 + (i % 500), monitor)));
        }

        var path = _tmp.Sub("long.retask");
        AtomicFile.WriteMacro(path, macro);
        var read = AtomicFile.ReadMacro(path);
        Assert.Equal(macro.Actions.Count, read.Actions.Count);
        Assert.Equal(macro.Actions[^1].TimeUs, read.Actions[^1].TimeUs);
        Assert.Equal(((MouseMoveAction)macro.Actions[^1]).Target, ((MouseMoveAction)read.Actions[^1]).Target);
    }

    [Fact]
    public void M2_028_A_damaged_draft_is_kept_and_reported_instead_of_dropped()
    {
        var draft = new DraftStore(_tmp.Path);
        File.WriteAllText(draft.FilePath, "not a macro");
        Assert.Null(draft.TryRecover());
        Assert.NotNull(draft.LastRecoveryError);
        Assert.False(File.Exists(draft.FilePath));
        var kept = Assert.Single(Directory.GetFiles(_tmp.Path, "draft-damaged-*.retask"));
        Assert.Equal("not a macro", File.ReadAllText(kept));
    }

    [Fact]
    public void M2_028_The_draft_is_written_off_the_calling_thread()
    {
        using var release = new ManualResetEventSlim();
        var draft = new DraftStore(_tmp.Path, (_, _) => release.Wait(TimeSpan.FromSeconds(10)));
        var started = Environment.TickCount64;
        Assert.True(draft.Tick(0, () => new Macro()));
        Assert.InRange(Environment.TickCount64 - started, 0, 1000);
        Assert.False(draft.Tick(DraftStore.IntervalMs + 1, () => new Macro())); // the previous write is still running: skipped
        release.Set();
        draft.WaitIdle();
        Assert.Equal(1, draft.Writes);
    }
}
