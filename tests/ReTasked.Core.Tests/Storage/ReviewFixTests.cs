using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Storage;

public sealed class ReviewFixTests : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private static Macro Sample()
    {
        var m = new Macro { Name = "Recording" };
        m.Actions.Add(new KeyAction(0, 0x41, 0x1E, false, true));
        m.Actions.Add(new KeyAction(50, 0x41, 0x1E, false, false));
        return m;
    }

    [Fact]
    public void M2_040_A_draft_that_cannot_be_deleted_does_not_hide_a_good_history_entry()
    {
        var draft = new DraftStore(_tmp.Sub("draft"));
        var keeper = new RecordingKeeper(new ScriptedDialogs(), new MacroSaver(_tmp.Sub("emergency")), new RecordingHistory(_tmp.Sub("history")), draft, () => DateTime.Now);
        Assert.True(draft.Tick(0, Sample));
        draft.WaitIdle();
        using (new FileStream(draft.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(keeper.RecordingFinished(Sample()));
        }

        Assert.NotNull(keeper.HistoryPath);
        Assert.True(File.Exists(keeper.HistoryPath));
    }

    [Fact]
    public async Task M2_040_Keeping_a_recording_never_waits_for_a_long_draft_write()
    {
        using var release = new ManualResetEventSlim();
        var draft = new DraftStore(_tmp.Sub("draft"), (path, macro) =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            AtomicFile.WriteMacro(path, macro);
        });
        Assert.True(draft.Tick(0, Sample));
        var clear = Task.Run(draft.Clear, TestContext.Current.CancellationToken);
        var first = await Task.WhenAny(clear, Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.True(first == clear, "Clear waited for the draft write");
        release.Set();
        draft.WaitIdle();
        Assert.False(File.Exists(draft.FilePath)); // the write that was running did not bring the draft back
    }

    [Fact]
    public void M2_040_Any_draft_write_error_is_reported()
    {
        var draft = new DraftStore(_tmp.Sub("draft"), (_, _) => throw new ArgumentException("bad path"));
        Assert.True(draft.Tick(0, Sample));
        draft.WaitIdle();
        Assert.Throws<ArgumentException>(() => draft.Tick(10_000, Sample));
    }

    private sealed class OutOfMemoryStream : MemoryStream
    {
        public OutOfMemoryStream()
            : base(new byte[64])
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new OutOfMemoryException();

        public override int Read(Span<byte> buffer) => throw new OutOfMemoryException();
    }

    [Fact]
    public void M2_040_A_file_too_big_for_memory_is_refused_instead_of_crashing()
    {
        using var input = new OutOfMemoryStream();
        Assert.Throws<MacroFormatException>(() => MacroReader.Read(input));
    }
}
