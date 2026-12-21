using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Storage;

internal sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retasked-test-" + Guid.NewGuid().ToString("N")[..10]);

    public string Sub(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

/// <summary>Scripted answers; records what was asked.</summary>
internal sealed class ScriptedDialogs : ISaveDialogs
{
    public Queue<UnsavedAnswer> Unsaved { get; } = new();

    public Queue<string?> Paths { get; } = new();

    public Queue<bool> Overwrite { get; } = new();

    public Queue<SaveFailedAnswer> Failed { get; } = new();

    public List<string> Asked { get; } = [];

    public List<SaveResult> Failures { get; } = [];

    public UnsavedAnswer AskUnsaved(string macroName)
    {
        Asked.Add("unsaved");
        return Unsaved.Dequeue();
    }

    public string? AskSavePath(string suggestedName)
    {
        Asked.Add("path");
        return Paths.Dequeue();
    }

    public bool ConfirmOverwrite(string path)
    {
        Asked.Add("overwrite");
        return Overwrite.Dequeue();
    }

    public SaveFailedAnswer SaveFailed(SaveResult result)
    {
        Asked.Add("failed");
        Failures.Add(result);
        return Failed.Dequeue();
    }
}

public sealed class StorageTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Local);
    private readonly TempFolder _tmp = new();
    private readonly ScriptedDialogs _dialogs = new();

    public void Dispose() => _tmp.Dispose();

    private static Macro Sample(string name = "Recording", int keys = 3)
    {
        var m = new Macro { Name = name };
        for (var i = 0; i < keys; i++)
        {
            m.Actions.Add(new KeyAction(i * 1000, 0x41 + i, 0x1E, false, true));
            m.Actions.Add(new KeyAction((i * 1000) + 50, 0x41 + i, 0x1E, false, false));
        }

        return m;
    }

    private RecordingKeeper NewKeeper(Action<string, Macro>? writeTarget = null) =>
        new(_dialogs, new MacroSaver(_tmp.Sub("emergency"), writeTarget), new RecordingHistory(_tmp.Sub("history")), new DraftStore(_tmp.Sub("draft")), () => Noon);

    private void AssertKept(RecordingKeeper k, Macro m)
    {
        Assert.Same(m, k.Current);
        Assert.True(k.Unsaved);
        Assert.NotNull(k.HistoryPath);
        Assert.Equal(m.Actions.Count, AtomicFile.ReadMacro(k.HistoryPath!).Actions.Count);
    }

    [Fact]
    public void M1_033_Draft_written_every_5_seconds_during_recording()
    {
        var draft = new DraftStore(_tmp.Sub("draft"));
        var m = Sample();
        var written = new List<long>();
        for (long t = 0; t <= 16_000; t += 250)
        {
            if (draft.Tick(t, () => m))
            {
                written.Add(t);
            }

            draft.WaitIdle(); // the write runs on a worker thread
        }

        Assert.Equal([0L, 5000L, 10_000L, 15_000L], written);
        Assert.Equal(m.Actions.Count, draft.TryRecover()!.Actions.Count);
    }

    [Fact]
    public void M1_033_Draft_survives_a_crash_and_is_recovered()
    {
        var draft = new DraftStore(_tmp.Sub("draft"));
        draft.Tick(0, () => Sample(keys: 5));
        draft.WaitIdle();
        var after = new DraftStore(_tmp.Sub("draft")); // next start
        Assert.Equal(10, after.TryRecover()!.Actions.Count);
    }

    [Fact]
    public void M1_033_Finished_recording_goes_to_history_before_the_draft_is_removed()
    {
        var draft = new DraftStore(_tmp.Sub("draft"));
        draft.Tick(0, () => Sample());
        var keeper = new RecordingKeeper(_dialogs, new MacroSaver(_tmp.Sub("emergency")), new RecordingHistory(_tmp.Sub("history")), draft, () => Noon);
        var m = Sample();
        keeper.RecordingFinished(m);
        draft.WaitIdle(); // the first draft write runs in the background; a write still running removes the draft when it ends
        AssertKept(keeper, m);
        Assert.False(File.Exists(draft.FilePath));
    }

    [Theory]
    [InlineData("unsaved-cancel")]
    [InlineData("save-then-path-cancel")]
    [InlineData("save-then-overwrite-no-then-path-cancel")]
    [InlineData("save-then-failure-close")]
    public void M1_033_Every_cancel_path_keeps_the_recording(string path)
    {
        var target = _tmp.Sub("out.retask");
        var fail = false;
        var keeper = NewKeeper((p, m) =>
        {
            if (fail)
            {
                throw new IOException("disk full");
            }

            AtomicFile.WriteMacro(p, m);
        });
        var m = Sample();
        keeper.RecordingFinished(m);
        switch (path)
        {
            case "unsaved-cancel":
                _dialogs.Unsaved.Enqueue(UnsavedAnswer.Cancel);
                break;
            case "save-then-path-cancel":
                _dialogs.Unsaved.Enqueue(UnsavedAnswer.Save);
                _dialogs.Paths.Enqueue(null);
                break;
            case "save-then-overwrite-no-then-path-cancel":
                File.WriteAllText(target, "existing");
                _dialogs.Unsaved.Enqueue(UnsavedAnswer.Save);
                _dialogs.Paths.Enqueue(target);
                _dialogs.Overwrite.Enqueue(false);
                _dialogs.Paths.Enqueue(null);
                break;
            default:
                fail = true;
                _dialogs.Unsaved.Enqueue(UnsavedAnswer.Save);
                _dialogs.Paths.Enqueue(target);
                _dialogs.Failed.Enqueue(SaveFailedAnswer.Close);
                break;
        }

        Assert.False(keeper.ConfirmReplace());
        AssertKept(keeper, m);
        if (path.StartsWith("save-then-overwrite", StringComparison.Ordinal))
        {
            Assert.Equal("existing", File.ReadAllText(target)); // never replaced without consent
        }

        // and saving still works afterwards
        fail = false;
        var good = _tmp.Sub("good.retask");
        _dialogs.Paths.Enqueue(good);
        Assert.True(keeper.SaveAs());
        Assert.False(keeper.Unsaved);
        Assert.Equal(m.Actions.Count, AtomicFile.ReadMacro(good).Actions.Count);
    }

    [Fact]
    public void M1_033_Discard_keeps_the_history_copy()
    {
        var keeper = NewKeeper();
        var m = Sample();
        keeper.RecordingFinished(m);
        _dialogs.Unsaved.Enqueue(UnsavedAnswer.Discard);
        Assert.True(keeper.ConfirmReplace());
        Assert.True(File.Exists(keeper.HistoryPath));
    }

    [Fact]
    public void M1_033_Overwrite_asks_first_and_replaces_only_on_yes()
    {
        var target = _tmp.Sub("out.retask");
        File.WriteAllText(target, "existing");
        var keeper = NewKeeper();
        keeper.RecordingFinished(Sample());
        _dialogs.Paths.Enqueue(target);
        _dialogs.Overwrite.Enqueue(true);
        Assert.True(keeper.SaveAs());
        Assert.Equal(["path", "overwrite"], _dialogs.Asked);
        Assert.Equal(6, AtomicFile.ReadMacro(target).Actions.Count);
    }

    [Fact]
    public void M1_033_History_keeps_the_newest_recordings()
    {
        var h = new RecordingHistory(_tmp.Sub("history"), keep: 3);
        for (var i = 0; i < 5; i++)
        {
            h.Add(Sample("r" + i), Noon.AddSeconds(i));
        }

        var list = h.List();
        Assert.Equal(3, list.Count);
        Assert.Equal("r4", AtomicFile.ReadMacro(list[0]).Name);
    }

    [Fact]
    public void M1_034_Access_denied_writes_an_emergency_copy_and_keeps_the_recording()
    {
        var keeper = NewKeeper((_, _) => throw new UnauthorizedAccessException("Controlled Folder Access"));
        var m = Sample("My macro");
        keeper.RecordingFinished(m);
        _dialogs.Paths.Enqueue(_tmp.Sub("Documents-protected.retask"));
        _dialogs.Failed.Enqueue(SaveFailedAnswer.OtherFolder);
        _dialogs.Paths.Enqueue(null);
        Assert.False(keeper.SaveAs());
        var failure = Assert.Single(_dialogs.Failures);
        Assert.Equal(SaveError.AccessDenied, failure.Error);
        Assert.NotNull(failure.EmergencyPath);
        Assert.StartsWith(_tmp.Sub("emergency"), failure.EmergencyPath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(m.Actions.Count, AtomicFile.ReadMacro(failure.EmergencyPath!).Actions.Count);
        AssertKept(keeper, m);
    }

    [Fact]
    public void M1_034_Atomic_write_leaves_no_temporary_files()
    {
        var target = _tmp.Sub("a.retask");
        AtomicFile.WriteMacro(target, Sample());
        AtomicFile.WriteMacro(target, Sample(keys: 1));
        Assert.Equal(["a.retask"], Directory.GetFiles(_tmp.Path).Select(Path.GetFileName));
        Assert.Equal(2, AtomicFile.ReadMacro(target).Actions.Count);
    }

    [Theory]
    [InlineData("a/b:c*?", "a_b_c__")]
    [InlineData("   ", "Recording")]
    [InlineData("Zażółć", "Zażółć")]
    public void M1_034_Safe_file_names(string name, string expected) => Assert.Equal(expected, AtomicFile.SafeName(name));
}
