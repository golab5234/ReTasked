using System.IO.Compression;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Storage;

public class LibraryTests
{
    private static void Put(string folder, string name)
    {
        AtomicFile.WriteMacro(Path.Combine(folder, name + ".retask"), new Macro { Name = name });
    }

    [Fact]
    public void M2_011_List_returns_macros_sorted_by_name_and_ignores_trash()
    {
        using var t = new TempFolder();
        Put(t.Path, "b");
        Put(t.Path, "A");
        var lib = new MacroLibrary(t.Path);
        lib.Delete(lib.List()[0].Path);
        Assert.Equal(["b"], lib.List().Select(e => e.Name));
        Assert.Single(Directory.GetFiles(Path.Combine(t.Path, ".trash")));
    }

    [Fact]
    public void M2_011_M2_001_Rename_and_duplicate_never_overwrite()
    {
        using var t = new TempFolder();
        Put(t.Path, "one");
        Put(t.Path, "two");
        var lib = new MacroLibrary(t.Path);
        var one = lib.List().First(e => e.Name == "one").Path;
        var copy = lib.Duplicate(one);
        Assert.Equal("one (2)", Path.GetFileNameWithoutExtension(copy));
        var renamed = lib.Rename(one, "two");
        Assert.Equal("two (2)", Path.GetFileNameWithoutExtension(renamed));
        Assert.Equal(3, lib.List().Count);
        Assert.Equal("two (2)", AtomicFile.ReadMacro(renamed).Name);
    }

    [Fact]
    public void M2_011_Restore_does_not_remove_an_unrecognised_suffix()
    {
        using var t = new TempFolder();
        const string name = "work-day-1-abcdefgh-abcdef-xyz";
        Put(t.Path, name);
        var lib = new MacroLibrary(t.Path);
        var trash = lib.Delete(lib.List()[0].Path);
        var original = Path.Combine(Path.GetDirectoryName(trash)!, name + ".retask");
        File.Move(trash, original);
        lib.Restore(original);
        Assert.Equal(name, Assert.Single(lib.List()).Name);
    }

    [Fact]
    public void M2_011_Restore_from_trash_returns_the_macro()
    {
        using var t = new TempFolder();
        Put(t.Path, "work-day-1");
        var lib = new MacroLibrary(t.Path);
        lib.Delete(lib.List()[0].Path);
        Assert.Empty(lib.List());
        Assert.Single(lib.Trashed());
        lib.Restore(lib.Trashed()[0]);
        Assert.Equal("work-day-1", Assert.Single(lib.List()).Name);
    }

    [Fact]
    public void M2_012_Backup_zips_macros_keeps_last_n_and_restores()
    {
        using var t = new TempFolder();
        var macros = t.Sub("m");
        Directory.CreateDirectory(macros);
        Put(macros, "a");
        var backup = new BackupService(macros, t.Sub("b"), keep: 2);
        var z1 = backup.Create(new DateTime(2026, 1, 1, 10, 0, 0));
        backup.Create(new DateTime(2026, 1, 2, 10, 0, 0));
        backup.Create(new DateTime(2026, 1, 3, 10, 0, 0));
        Assert.Equal(2, backup.List().Count);
        Assert.False(File.Exists(z1));
        File.Delete(Path.Combine(macros, "a.retask"));
        backup.Restore(backup.List()[0]);
        Assert.True(File.Exists(Path.Combine(macros, "a.retask")));
    }

    [Fact]
    public void M2_012_Restore_avoids_existing_and_reserved_names()
    {
        using var t = new TempFolder();
        Put(t.Path, "a");
        var service = new BackupService(t.Path, t.Sub("backups"));
        var zip = service.Create(DateTime.Today);
        service.Restore(zip);
        service.Restore(zip);
        Assert.Equal(3, Directory.GetFiles(t.Path, "*.retask").Length);
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("../outside.retask")]
    [InlineData(@"..\outside.retask")]
    [InlineData("nested/file.retask")]
    [InlineData(@"C:\outside.retask")]
    [InlineData("a:stream.retask")]
    [InlineData("CON.retask")]
    [InlineData("A.retask")]
    [InlineData("too-large.retask")]
    public void M2_012_M2_004_Reject_unsafe_duplicate_and_oversized_entries_before_writing(string name)
    {
        using var t = new TempFolder();
        var zip = t.Sub("unsafe.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var entry in new[] { "a.retask", name })
            {
                using var output = z.CreateEntry(entry).Open();
                output.WriteByte(1);
            }
        }

        var limits = new MacroLimits { MaxTotalBytes = name == "too-large.retask" ? 1 : 1000 };
        var folder = t.Sub("macros");
        var service = new BackupService(folder, t.Path);
        Assert.Throws<InvalidDataException>(() => service.Restore(zip, limits));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void M2_012_M2_004_Restore_rejects_path_traversal()
    {
        using var t = new TempFolder();
        var macros = t.Sub("m");
        Directory.CreateDirectory(macros);
        var zip = t.Sub("evil.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntry("../escape.retask");
        }

        var backup = new BackupService(macros, t.Sub("b"), keep: 2);
        Assert.Throws<InvalidDataException>(() => backup.Restore(zip));
        Assert.False(File.Exists(t.Sub("escape.retask")));
    }
}
