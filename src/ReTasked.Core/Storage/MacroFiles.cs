using System.Globalization;
using ReTasked.Core.Format;
using ReTasked.Core.Model;

namespace ReTasked.Core.Storage;

/// <summary>Writes a file through a temporary file in the same folder and a rename, so a crash never leaves half a file.</summary>
public static class AtomicFile
{
    public static void WriteMacro(string path, Macro macro)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(macro);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? throw new ArgumentException("No folder in " + path, nameof(path));
        Directory.CreateDirectory(folder);
        var tmp = Path.Combine(folder, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            using (var s = new FileStream(tmp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                MacroWriter.Write(macro, s);
                s.Flush(flushToDisk: true);
            }

            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                File.Delete(tmp);
            }
        }
    }

    public static Macro ReadMacro(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return MacroReader.Read(s);
    }

    /// <summary>A file name made from a macro name: invalid characters replaced, never empty, at most 60 characters.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = (name ?? string.Empty).Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim('.', ' ');
        if (s.Length > 60)
        {
            s = s[..60];
        }

        return s.Length == 0 ? "Recording" : s;
    }

    /// <summary>A macro name whose file does not exist yet in <paramref name="folder"/>: name, name (2), name (3)...</summary>
    public static string UniqueName(string folder, string name)
    {
        var candidate = name;
        for (var i = 2; File.Exists(Path.Combine(folder, candidate + Format.MacroFormat.FileExtension)); i++)
        {
            candidate = name + " (" + i.ToString(CultureInfo.InvariantCulture) + ")";
        }

        return candidate;
    }

    internal const string StampFormat = "yyyyMMdd-HHmmss-fff";

    public static string Stamp(DateTime local) => local.ToString(StampFormat, CultureInfo.InvariantCulture);
}

/// <summary>The working save of the recording in progress (LocalAppData), written every <see cref="IntervalMs"/>.
/// Contains only what the privacy gate already committed.</summary>
public sealed class DraftStore(string folder)
{
    public const long IntervalMs = 5000;
    private long _lastMs = long.MinValue;

    public string FilePath { get; } = Path.Combine(folder, "draft.retask");

    public int Writes { get; private set; }

    /// <summary>Called often during recording; writes when <see cref="IntervalMs"/> passed since the last write. Returns true when written.</summary>
    public bool Tick(long nowMs, Func<Macro> snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (_lastMs != long.MinValue && nowMs - _lastMs < IntervalMs)
        {
            return false;
        }

        _lastMs = nowMs;
        AtomicFile.WriteMacro(FilePath, snapshot());
        Writes++;
        return true;
    }

    public void Reset() => _lastMs = long.MinValue;

    /// <summary>A draft left by a crash or power loss, or null.</summary>
    public Macro? TryRecover()
    {
        try
        {
            return File.Exists(FilePath) ? AtomicFile.ReadMacro(FilePath) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or MacroFormatException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
    }
}

/// <summary>The last <see cref="Keep"/> finished recordings (LocalAppData\history), newest first.</summary>
public sealed class RecordingHistory(string folder, int keep = 20)
{
    public int Keep { get; } = keep;

    public string Folder { get; } = folder;

    public string Add(Macro macro, DateTime local)
    {
        var path = Path.Combine(Folder, "rec-" + AtomicFile.Stamp(local) + ".retask");
        AtomicFile.WriteMacro(path, macro);
        // The entry just written is never the one removed (with the clock set back its name sorts as the oldest).
        foreach (var old in List().Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).Skip(Keep - 1))
        {
            File.Delete(old);
        }

        return path;
    }

    public IReadOnlyList<string> List() =>
        Directory.Exists(Folder)
            ? [.. Directory.EnumerateFiles(Folder, "rec-*.retask").OrderByDescending(p => Path.GetFileName(p), StringComparer.Ordinal)]
            : [];
}

public enum SaveError
{
    None,

    /// <summary>Access denied: Controlled Folder Access, permissions or a read-only folder.</summary>
    AccessDenied,

    /// <summary>Any other IO error (disk full, path too long, device gone).</summary>
    Io,
}

/// <param name="EmergencyPath">Where the emergency copy was written when the save failed (null when it worked or the copy failed too).</param>
public sealed record SaveResult(bool Ok, SaveError Error, string? EmergencyPath, string? Message);

/// <summary>Saves a macro to the user's chosen path; on any failure writes an emergency copy to LocalAppData and reports it.
/// Never throws for IO problems.</summary>
public sealed class MacroSaver(string emergencyFolder, Action<string, Macro>? writeTarget = null)
{
    private readonly Action<string, Macro> _write = writeTarget ?? AtomicFile.WriteMacro;

    public string EmergencyFolder { get; } = emergencyFolder;

    public SaveResult Save(Macro macro, string path, DateTime local)
    {
        ArgumentNullException.ThrowIfNull(macro);
        try
        {
            _write(path, macro);
            return new SaveResult(true, SaveError.None, null, null);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or NotSupportedException or ArgumentException)
        {
            var error = e is UnauthorizedAccessException ? SaveError.AccessDenied : SaveError.Io;
            return new SaveResult(false, error, Emergency(macro, local), e.GetType().Name);
        }
    }

    private string? Emergency(Macro macro, DateTime local)
    {
        try
        {
            var path = Path.Combine(EmergencyFolder, AtomicFile.SafeName(macro.Name) + "-" + AtomicFile.Stamp(local) + ".retask");
            AtomicFile.WriteMacro(path, macro);
            return path;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
