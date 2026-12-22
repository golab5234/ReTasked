using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Storage;

public sealed class LibraryIndexTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "retasked-index-" + Guid.NewGuid().ToString("N"), "za\u017C\u00F3\u0142\u0107");

    private string File1 => Path.Combine(_folder, "library.json");

    private static readonly Hotkey CtrlF1 = new(0x70, HotkeyModifiers.Control);
    private static readonly Hotkey F6 = new(0x75);
    private const string ShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    public void Dispose()
    {
        var root = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void M2_049_Shortcuts_and_consent_survive_a_restart_with_Polish_file_names()
    {
        var index = LibraryIndex.Load(File1);
        index.SetShortcut("\u017B\u00F3\u0142ta farma.retask", CtrlF1);
        index.SetShortcut("b.retask", F6);
        index.Trust("b.retask", ShaA);
        index.Save();

        var again = LibraryIndex.Load(File1);
        Assert.False(again.Repaired);
        Assert.Equal(CtrlF1, again.ShortcutOf("\u017B\u00F3\u0142ta farma.retask"));
        Assert.Equal("b.retask", again.FileOf(F6));
        Assert.True(again.IsTrusted("B.RETASK", ShaA)); // file names ignore case, like Windows
        Assert.False(again.IsTrusted("b.retask", ShaB));
        Assert.Contains("Ctrl+F1", File.ReadAllText(File1), StringComparison.Ordinal);
    }

    [Fact]
    public void M2_049_A_new_shortcut_replaces_the_old_one_and_null_removes_it()
    {
        var index = LibraryIndex.Load(File1);
        index.SetShortcut("a.retask", CtrlF1);
        index.SetShortcut("a.retask", F6);
        Assert.Null(index.FileOf(CtrlF1));
        Assert.Equal(F6, Assert.Single(index.Shortcuts).Key);
        index.SetShortcut("a.retask", null);
        Assert.Empty(index.Shortcuts);
    }

    [Fact]
    public void M2_049_A_damaged_file_is_kept_as_bak_and_bad_entries_do_not_drop_the_good_ones()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, "{ not json");
        var index = LibraryIndex.Load(File1);
        Assert.True(index.Repaired);
        Assert.Empty(index.Shortcuts);
        Assert.True(File.Exists(File1 + ".bak"));

        File.WriteAllText(File1, """
            {"schemaVersion":1,"future":{"x":1},"shortcuts":{"a.retask":"Ctrl+F1","b.retask":"Pause","c.retask":"nonsense","..\\d.retask":"F7","e.retask":"Ctrl+F1","f.retask":5,"g.retask":"F6"},
             "approved":{"a.retask":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","g.retask":"short"}}
            """);
        index = LibraryIndex.Load(File1);
        Assert.True(index.Repaired);
        Assert.Equal(["a.retask", "g.retask"], index.Shortcuts.Select(s => s.File)); // Pause, nonsense, a path, a duplicate and a number are dropped
        Assert.True(index.IsTrusted("a.retask", ShaA));
        Assert.False(index.IsTrusted("g.retask", "short"));
        index.Save();
        Assert.Contains("\"future\"", File.ReadAllText(File1), StringComparison.Ordinal); // keys of a newer version stay
    }

    [Fact]
    public void M2_051_Rename_moves_the_shortcut_and_the_consent_and_delete_removes_both()
    {
        var index = LibraryIndex.Load(File1);
        index.SetShortcut("a.retask", F6);
        index.Trust("a.retask", ShaA);
        index.Renamed("a.retask", "new.retask", ShaA, ShaB); // the name is inside the file, so its hash changes
        Assert.Equal("new.retask", index.FileOf(F6));
        Assert.True(index.IsTrusted("new.retask", ShaB));
        Assert.False(index.IsTrusted("a.retask", ShaA));

        index.Renamed("new.retask", "b.retask", ShaA, ShaB); // changed outside since the consent: the new name is not trusted
        Assert.False(index.IsTrusted("b.retask", ShaB));
        index.Trust("b.retask", ShaB);
        index.Remove("b.retask");
        Assert.Empty(index.Shortcuts);
        Assert.False(index.IsTrusted("b.retask", ShaB));
    }

    [Fact]
    public void M2_049_An_unreadable_file_is_never_overwritten_with_an_empty_one()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File1, """{"schemaVersion":1,"shortcuts":{"a.retask":"F6"}}""");
        using (new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = LibraryIndex.Load(File1);
            Assert.True(locked.Unreadable);
            Assert.False(locked.Save());
        }

        Assert.Equal("a.retask", LibraryIndex.Load(File1).FileOf(F6));
    }
}
