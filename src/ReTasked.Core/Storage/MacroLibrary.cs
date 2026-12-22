using System.Globalization;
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

    public string Rename(string path, string newName) => Rename(path, newName, out _, out _);

    /// <summary>Also gives the SHA-256 of the content that was read and of the content that was written.</summary>
    public string Rename(string path, string newName, out string before, out string after)
    {
        var macro = AtomicFile.ReadMacro(path, out before);
        var target = FreePath(AtomicFile.SafeName(newName), except: path);
        macro.Name = Path.GetFileNameWithoutExtension(target);
        AtomicFile.WriteMacro(target, macro, out after);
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
        var cut = name.Length - AtomicFile.StampFormat.Length - 1;
        var baseName = cut > 0 && name[cut] == '-' && DateTime.TryParseExact(name.AsSpan(cut + 1),
            AtomicFile.StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? name[..cut] : name;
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
    public void Restore(string zipPath, MacroLimits? limits = null)
    {
        limits ??= MacroLimits.Default;
        using var z = ZipFile.OpenRead(zipPath);
        if (z.Entries.Count > limits.MaxEntries)
        {
            throw new InvalidDataException("Too many files in backup.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = limits.MaxTotalBytes;
        foreach (var e in z.Entries)
        {
            var name = Path.GetFileName(e.FullName);
            if (name != e.FullName || name.Contains('\\') || name.Contains(':')
                || name.Length > 255 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || !name.EndsWith(MacroLibrary.Extension, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name))
                || IsDevice(name) || !names.Add(name) || e.Length <= 0 || e.Length > remaining)
            {
                throw new InvalidDataException("Invalid macro entry in backup.");
            }
            remaining -= e.Length;
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(macrosFolder));
        var targets = z.Entries.Select(e => RestorePath(root, Path.GetFileName(e.FullName), names)).ToArray();
        Directory.CreateDirectory(macrosFolder);
        var buffer = new byte[81920];
        var created = new List<string>();
        try
        {
            for (var i = 0; i < targets.Length; i++)
            {
                var entry = z.Entries[i];
                using var input = entry.Open();
                using var output = new FileStream(targets[i], FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(targets[i]);
                var left = entry.Length;
                while (left > 0)
                {
                    var count = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (count == 0)
                    {
                        throw new InvalidDataException("Truncated backup entry.");
                    }
                    output.Write(buffer, 0, count);
                    left -= count;
                }
                if (input.ReadByte() != -1)
                {
                    throw new InvalidDataException("Oversized backup entry.");
                }
            }
        }
        catch
        {
            foreach (var path in created)
            {
                File.Delete(path);
            }
            throw;
        }
    }

    private static bool IsDevice(string name)
    {
        var first = name[..name.IndexOf('.')].TrimEnd().ToUpperInvariant();
        return first is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || first.Length == 4 && first[..3] is "COM" or "LPT" && "0123456789\u00b9\u00b2\u00b3".Contains(first[3]);
    }

    private static string RestorePath(string root, string name, HashSet<string> reserved)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var candidate = name;
        for (var i = 1; ; i++)
        {
            var path = Path.GetFullPath(Path.Combine(root, candidate));
            if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Restore target outside macro folder.");
            }
            if (!Path.Exists(path) && (candidate == name || reserved.Add(candidate)))
            {
                return path;
            }
            var suffix = (i == 1 ? " (restored)" : $" (restored {i})") + MacroLibrary.Extension;
            candidate = stem[..Math.Min(stem.Length, 255 - suffix.Length)] + suffix;
        }
    }
}
