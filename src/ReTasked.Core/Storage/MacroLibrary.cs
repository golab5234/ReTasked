using System.IO.Compression;
using ReTasked.Core.Format;

namespace ReTasked.Core.Storage;

public sealed record LibraryEntry(string Name, string Path, DateTime ModifiedUtc, long Size);

/// <summary>The macro folder as a library: list, rename, duplicate and a soft delete to <c>.trash</c> (never a hard delete).</summary>
public sealed class MacroLibrary(string folder)
{
    public const string Extension = ".retask";

    public string Folder { get; } = folder;

    private string TrashFolder => Path.Combine(Folder, ".trash");

    public IReadOnlyList<LibraryEntry> List() =>
        !Directory.Exists(Folder)
            ? []
            : [.. Directory.EnumerateFiles(Folder, "*" + Extension)
                .Select(p => new FileInfo(p))
                .Select(f => new LibraryEntry(Path.GetFileNameWithoutExtension(f.Name), f.FullName, f.LastWriteTimeUtc, f.Length))
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];

    public string Rename(string path, string newName)
    {
        var macro = AtomicFile.ReadMacro(path);
        var target = FreePath(AtomicFile.SafeName(newName), except: path);
        macro.Name = Path.GetFileNameWithoutExtension(target);
        AtomicFile.WriteMacro(target, macro);
        if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
        }

        return target;
    }

    public string Duplicate(string path)
    {
        var macro = AtomicFile.ReadMacro(path);
        var target = FreePath(Path.GetFileNameWithoutExtension(path), except: null);
        macro.Name = Path.GetFileNameWithoutExtension(target);
        AtomicFile.WriteMacro(target, macro);
        return target;
    }

    public string Delete(string path)
    {
        Directory.CreateDirectory(TrashFolder);
        var target = Path.Combine(TrashFolder, Path.GetFileNameWithoutExtension(path) + "-" + AtomicFile.Stamp(DateTime.Now) + Extension);
        File.Move(path, target, overwrite: false);
        return target;
    }

    public IReadOnlyList<string> Trashed() =>
        Directory.Exists(TrashFolder) ? [.. Directory.EnumerateFiles(TrashFolder, "*" + Extension).Order(StringComparer.Ordinal)] : [];

    public string Restore(string trashedPath)
    {
        var name = Path.GetFileNameWithoutExtension(trashedPath);
        var cut = name.LastIndexOf('-');
        cut = cut > 0 ? name.LastIndexOf('-', cut - 1) : -1;
        var baseName = cut > 0 ? name[..cut] : name;
        var target = FreePath(baseName, except: null);
        File.Move(trashedPath, target);
        return target;
    }

    private string FreePath(string baseName, string? except)
    {
        for (var i = 1; ; i++)
        {
            var name = i == 1 ? baseName : baseName + " (" + i + ")";
            var candidate = Path.Combine(Folder, name + Extension);
            if (!File.Exists(candidate) || (except is not null && string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }
    }
}

/// <summary>Zip backups of the macro folder; keeps the newest <c>keep</c>; restore never writes outside the macro folder.</summary>
public sealed class BackupService(string macrosFolder, string backupFolder, int keep = 10)
{
    public string Create(DateTime local)
    {
        Directory.CreateDirectory(backupFolder);
        var zip = Path.Combine(backupFolder, "backup-" + AtomicFile.Stamp(local) + ".zip");
        var tmp = zip + ".tmp";
        using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var f in Directory.EnumerateFiles(macrosFolder, "*" + MacroLibrary.Extension))
            {
                z.CreateEntryFromFile(f, Path.GetFileName(f), CompressionLevel.Optimal);
            }
        }

        File.Move(tmp, zip, overwrite: true);
        foreach (var old in List().Skip(keep))
        {
            File.Delete(old);
        }

        return zip;
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<string> List() =>
        Directory.Exists(backupFolder)
            ? [.. Directory.EnumerateFiles(backupFolder, "backup-*.zip").OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal)]
            : [];

    /// <summary>Extracts macros; an existing file is kept as a copy with a suffix, never overwritten.</summary>
    public void Restore(string zipPath)
    {
        var root = Path.GetFullPath(macrosFolder) + Path.DirectorySeparatorChar;
        using var z = ZipFile.OpenRead(zipPath);
        foreach (var e in z.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(macrosFolder, e.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || e.FullName.Contains('/') || e.FullName.Contains('\\'))
            {
                throw new InvalidDataException("Unsafe entry in backup: " + e.FullName);
            }
        }
        Directory.CreateDirectory(macrosFolder);
        foreach (var e in z.Entries.Where(e => e.Length > 0))
        {
            var name = Path.GetFileName(e.FullName);
            var target = Path.Combine(macrosFolder, name);
            if (File.Exists(target))
            {
                target = Path.Combine(macrosFolder, Path.GetFileNameWithoutExtension(name) + " (restored)" + Path.GetExtension(name));
            }

            using var input = e.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
    }
}
