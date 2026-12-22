using System.Globalization;
using ReTasked.Core.Format;
using ReTasked.Core.Model;

namespace ReTasked.Core.Storage;

/// <summary>Writes a file through a temporary file in the same folder and a rename, so a crash never leaves half a file.</summary>
public static class AtomicFile
{
    public static void WriteMacro(string path, Macro macro) => WriteMacro(path, macro, out _);

    /// <summary>Writes a macro and gives the SHA-256 of exactly the content that was written, whatever happens to the file afterwards.</summary>
    public static void WriteMacro(string path, Macro macro, out string sha256)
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
                s.Position = 0;
                sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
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

    /// <summary>Reads a macro and the SHA-256 of exactly the content that was read: nobody can write the file in between.</summary>
    public static Macro ReadMacro(string path, out string sha256)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
        s.Position = 0;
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

/// <summary>The working save of the recording in progress (LocalAppData), written every <see cref="IntervalMs"/> on a worker thread
/// (a long recording takes seconds to compress; the window must not stall). Contains only what the privacy gate already committed.</summary>
public sealed class DraftStore(string folder, Action<string, Macro>? write = null)
{
    public const long IntervalMs = 5000;
    private readonly Action<string, Macro> _write = write ?? AtomicFile.WriteMacro;
    private readonly Lock _lock = new();
    private long _lastMs = long.MinValue;
    private Task _pending = Task.CompletedTask;
    private Exception? _failure;
    private bool _clearAfterWrite;
    private int _writes;

    public string FilePath { get; } = Path.Combine(folder, "draft.retask");

    public int Writes => Volatile.Read(ref _writes);

    /// <summary>Why the last <see cref="TryRecover"/> found a draft it could not read (the file is kept as draft-damaged-*.retask); null otherwise.</summary>
    public string? LastRecoveryError { get; private set; }

    /// <summary>Called often during recording; starts a write when <see cref="IntervalMs"/> passed since the last one and none is running.
    /// Returns true when a write was started. A failure of the previous write is thrown here (IOException or UnauthorizedAccessException).</summary>
    public bool Tick(long nowMs, Func<Macro> snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_lock)
        {
            if (_failure is { } failure)
            {
                _failure = null;
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            }

            if ((_lastMs != long.MinValue && nowMs - _lastMs < IntervalMs) || !_pending.IsCompleted)
            {
                return false;
            }

            _lastMs = nowMs;
            var macro = snapshot();
            _pending = Task.Run(() =>
            {
                try
                {
                    _write(FilePath, macro);
                    Interlocked.Increment(ref _writes);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    lock (_lock)
                    {
                        _failure = e; // any error is reported by the next tick; the draft never stops silently
                    }
                }

                lock (_lock)
                {
                    if (_clearAfterWrite)
                    {
                        _clearAfterWrite = false;
                        DeleteDraft();
                    }
                }
            });
            return true;
        }
    }

    /// <summary>Waits for a write that is still running.</summary>
    public void WaitIdle()
    {
        Task pending;
        lock (_lock)
        {
            pending = _pending;
        }

        pending.Wait();
    }

    /// <summary>A new recording: the next tick writes at once. Never waits (it can run on the hook thread).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _lastMs = long.MinValue;
            _failure = null;
        }
    }

    /// <summary>A draft left by a crash or power loss, or null. A draft that cannot be read is renamed, never overwritten by the next recording.</summary>
    public Macro? TryRecover()
    {
        LastRecoveryError = null;
        try
        {
            return File.Exists(FilePath) ? AtomicFile.ReadMacro(FilePath) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or MacroFormatException)
        {
            LastRecoveryError = e.Message;
            try
            {
                File.Move(FilePath, Path.Combine(folder, "draft-damaged-" + AtomicFile.Stamp(DateTime.Now) + ".retask"));
            }
            catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException)
            {
                // the draft stays where it is
            }

            return null;
        }
    }

    /// <summary>The recording was kept: remove the draft. Never waits (it runs on the UI path): a write still running deletes the
    /// draft when it ends, so it cannot bring the draft back.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            if (!_pending.IsCompleted)
            {
                _clearAfterWrite = true;
                return;
            }
        }

        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
    }

    private void DeleteDraft()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                File.Delete(FilePath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the draft stays; the next recording overwrites it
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
/// <param name="Sha256">Of the content that was written (null when it failed).</param>
public sealed record SaveResult(bool Ok, SaveError Error, string? EmergencyPath, string? Message, string? Sha256 = null);

/// <summary>Saves a macro to the user's chosen path; on any failure writes an emergency copy to LocalAppData and reports it.
/// Never throws for IO problems.</summary>
public sealed class MacroSaver(string emergencyFolder, Action<string, Macro>? writeTarget = null)
{
    public string EmergencyFolder { get; } = emergencyFolder;

    public SaveResult Save(Macro macro, string path, DateTime local)
    {
        ArgumentNullException.ThrowIfNull(macro);
        try
        {
            string? sha256 = null;
            if (writeTarget is null)
            {
                AtomicFile.WriteMacro(path, macro, out sha256);
            }
            else
            {
                writeTarget(path, macro);
            }

            return new SaveResult(true, SaveError.None, null, null, sha256);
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
