using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Storage;

public sealed class SaveSafetyTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Local);
    private readonly TempFolder _tmp = new();
    private readonly ScriptedDialogs _dialogs = new();
    private DateTime _now = Noon;

    public void Dispose() => _tmp.Dispose();

    private static Macro Sample(string name = "Recording", int keys = 1)
    {
        var m = new Macro { Name = name };
        for (var i = 0; i < keys; i++)
        {
            m.Actions.Add(new KeyAction(i * 1000, 0x41 + i, 0x1E, false, true));
            m.Actions.Add(new KeyAction((i * 1000) + 50, 0x41 + i, 0x1E, false, false));
        }

        return m;
    }

    private RecordingKeeper NewKeeper() =>
        new(_dialogs, new MacroSaver(_tmp.Sub("emergency")), new RecordingHistory(_tmp.Sub("history")), new DraftStore(_tmp.Sub("draft")), () => _now);

    [Fact]
    public void M2_025_The_suggested_file_name_never_names_an_existing_macro()
    {
        var folder = _tmp.Sub("macros");
        Directory.CreateDirectory(folder);
        Assert.Equal("Recording", AtomicFile.UniqueName(folder, "Recording"));
        File.WriteAllText(Path.Combine(folder, "Recording.retask"), "x");
        File.WriteAllText(Path.Combine(folder, "Recording (2).retask"), "x");
        Assert.Equal("Recording (3)", AtomicFile.UniqueName(folder, "Recording"));
        Assert.Equal("Other", AtomicFile.UniqueName(Path.Combine(folder, "missing"), "Other"));
    }

    [Fact]
    public void M2_025_Save_as_asks_before_replacing_a_file_that_changed_since_it_was_saved()
    {
        var keeper = NewKeeper();
        keeper.RecordingFinished(Sample());
        var a = _tmp.Sub("A.retask");
        _dialogs.Paths.Enqueue(a);
        Assert.True(keeper.SaveAs());
        // The library renamed A away and another macro to A.
        File.Delete(a);
        AtomicFile.WriteMacro(a, Sample("Other", keys: 3));
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(5));
        _dialogs.Paths.Enqueue(a);
        _dialogs.Overwrite.Enqueue(false);
        _dialogs.Paths.Enqueue(null);
        Assert.False(keeper.SaveAs());
        Assert.Contains("overwrite", _dialogs.Asked);
        Assert.Equal("Other", AtomicFile.ReadMacro(a).Name);
    }

    [Fact]
    public void M2_038_A_name_with_a_dot_still_gets_the_macro_extension()
    {
        var keeper = NewKeeper();
        keeper.RecordingFinished(Sample());
        var typed = _tmp.Sub("Farm v1.2"); // the dialog takes ".2" for an extension and adds nothing
        _dialogs.Paths.Enqueue(typed);
        Assert.True(keeper.SaveAs());
        Assert.Equal(typed + ".retask", keeper.SavedPath);
        Assert.True(File.Exists(typed + ".retask"));
        Assert.False(File.Exists(typed));
    }

    [Fact]
    public void M2_025_Saving_the_same_file_again_does_not_ask()
    {
        var keeper = NewKeeper();
        keeper.RecordingFinished(Sample());
        var a = _tmp.Sub("A.retask");
        _dialogs.Paths.Enqueue(a);
        _dialogs.Paths.Enqueue(a);
        Assert.True(keeper.SaveAs());
        Assert.True(keeper.SaveAs());
        Assert.DoesNotContain("overwrite", _dialogs.Asked);
    }

    [Fact]
    public void M2_027_A_recording_saved_with_the_clock_set_back_stays_in_the_history()
    {
        var history = new RecordingHistory(_tmp.Sub("history"));
        for (var i = 0; i < history.Keep; i++)
        {
            history.Add(Sample(), Noon.AddMinutes(i));
        }

        var newest = history.Add(Sample("newest"), Noon.AddDays(-1));
        Assert.True(File.Exists(newest));
        Assert.Equal(history.Keep, history.List().Count);
    }

    [Fact]
    public void M2_027_Edits_of_a_recording_reuse_its_history_entry()
    {
        var keeper = NewKeeper();
        var history = new RecordingHistory(_tmp.Sub("history"));
        keeper.RecordingFinished(Sample("first"));
        _now = _now.AddMinutes(1);
        keeper.RecordingFinished(Sample("second"));
        for (var i = 0; i < 25; i++)
        {
            _now = _now.AddSeconds(1);
            Assert.True(keeper.Edited(Sample("second", keys: 2)));
        }

        Assert.Equal(2, history.List().Count);
        Assert.Equal(4, AtomicFile.ReadMacro(keeper.HistoryPath!).Actions.Count);
        Assert.True(keeper.Unsaved);
    }

    [Fact]
    public void M2_027_An_edited_opened_file_gets_its_own_history_entry()
    {
        var keeper = NewKeeper();
        keeper.RecordingFinished(Sample("recording"));
        var recorded = keeper.HistoryPath!;
        var file = _tmp.Sub("opened.retask");
        AtomicFile.WriteMacro(file, Sample("opened"));
        keeper.Opened(AtomicFile.ReadMacro(file), file);
        _now = _now.AddMinutes(1);
        Assert.True(keeper.Edited(Sample("opened", keys: 2)));
        Assert.Equal("recording", AtomicFile.ReadMacro(recorded).Name);
        Assert.NotEqual(recorded, keeper.HistoryPath);
    }

    [Fact]
    public void M2_027_A_history_write_error_is_reported()
    {
        File.WriteAllText(_tmp.Sub("history"), "a file where the history folder should be");
        var keeper = NewKeeper();
        Assert.False(keeper.RecordingFinished(Sample()));
        Assert.NotNull(keeper.HistoryError);
        Assert.True(keeper.Unsaved);
    }
}
