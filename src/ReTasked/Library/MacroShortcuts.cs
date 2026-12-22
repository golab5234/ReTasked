using System.IO;
using ReTasked.Core.Format;
using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using ReTasked.Platform.Safety;

namespace ReTasked.Library;

/// <summary>Connects the shortcuts of library macros with the running program. A press reads the file once, compares the SHA-256 of that
/// content with the user's consent and only then plays it; anything else (missing, damaged, changed, foreign) ends in a message or the
/// preview. Used on the UI thread.</summary>
public sealed class MacroShortcuts(LibraryIndex index, MacroLibrary library)
{
    private bool _running;

    /// <summary>Applies the shortcuts to the running program; null without a session.</summary>
    public Func<IReadOnlyList<Hotkey>, IReadOnlyList<MacroHotkeyRegistration>?> Apply { get; init; } = _ => null;

    public Func<HotkeySettings> ProgramKeys { get; init; } = () => HotkeySettings.Default;

    /// <summary>Pauses (true) and restores (false) every global shortcut while one is typed.</summary>
    public Action<bool> Suspend { get; init; } = _ => { };

    public Func<bool> Idle { get; init; } = () => true;

    public Func<int> StopTicket { get; init; } = () => 0;

    /// <summary>Starts the playback; the ticket is refused when Stop was pressed in the meantime.</summary>
    public Func<Macro, int, bool> Play { get; init; } = (_, _) => false;

    /// <summary>The preview with the question; the flag says that the file changed since the user approved it.</summary>
    public Func<Macro, bool, bool> Ask { get; init; } = (_, _) => false;

    /// <summary>(localisation key, argument) for the bar.</summary>
    public Action<string, string?> Message { get; init; } = (_, _) => { };

    public MacroLibrary Library { get; } = library;

    public IReadOnlyList<(string File, Hotkey Key)> All => index.Shortcuts;

    public Hotkey? Of(string file) => index.ShortcutOf(file);

    /// <summary>Files with a shortcut that are not in the folder any more (moved, renamed or deleted outside the program).</summary>
    public IReadOnlyList<string> Missing => [.. index.Shortcuts.Select(s => s.File).Where(f => !File.Exists(PathOf(f)))];

    /// <summary>Registers every shortcut that does not collide with the program's own keys. Returns the files whose shortcut is off.</summary>
    public IReadOnlyList<string> ApplyAll()
    {
        var program = ProgramKeys();
        var usable = index.Shortcuts.Where(s => HotkeyRules.MacroProblem(s.Key, program) is null).ToList();
        var results = Apply([.. usable.Select(s => s.Key)]);
        var refused = results?.Where(r => !r.Registered).Select(r => r.Key).ToHashSet() ?? [];
        return [.. index.Shortcuts.Where(s => !usable.Contains(s) || refused.Contains(s.Key)).Select(s => s.File)];
    }

    /// <summary>Why the shortcut cannot be given to the macro, or null. A key of another macro is reported through <paramref name="otherFile"/>.</summary>
    public HotkeyProblem? Check(string file, Hotkey key, out string? otherFile)
    {
        otherFile = index.FileOf(key) is { } other && !string.Equals(other, file, StringComparison.OrdinalIgnoreCase) ? other : null;
        return HotkeyRules.MacroProblem(key, ProgramKeys());
    }

    /// <summary>Sets (or removes, with null) the shortcut of a macro at once and saves it. Returns the registration, null when there is none.</summary>
    public MacroHotkeyRegistration? Set(string file, Hotkey? key)
    {
        if (key is { } k && (Check(file, k, out var other) is not null || other is not null))
        {
            throw new ArgumentException("The shortcut breaks the rules.", nameof(key));
        }

        index.SetShortcut(file, key);
        Save();
        var program = ProgramKeys();
        var results = Apply([.. index.Shortcuts.Select(s => s.Key).Where(s => HotkeyRules.MacroProblem(s, program) is null)]);
        return results?.FirstOrDefault(r => r.Key == key);
    }

    public string Rename(string path, string newName)
    {
        var before = Hash(path);
        var target = Library.Rename(path, newName);
        index.Renamed(Path.GetFileName(path), Path.GetFileName(target), before, Hash(target));
        Save();
        return target;
    }

    public void Delete(string path)
    {
        Library.Delete(path);
        index.Remove(Path.GetFileName(path));
        Save();
        ApplyAll();
    }

    /// <summary>A macro was saved to <paramref name="path"/>. A trusted one (recorded here, or accepted in the preview) needs no preview later.</summary>
    public void Saved(string path, bool trusted)
    {
        if (!trusted || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(PathOf(Path.GetFileName(path))), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            index.Trust(Path.GetFileName(path), Hash(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // the preview will ask
        }

        Save();
    }

    /// <summary>A shortcut was pressed while nothing was recorded or played.</summary>
    public async Task Pressed(Hotkey key, int ticket)
    {
        if (_running || index.FileOf(key) is not { } file)
        {
            return; // a second press while the first one is being read or previewed
        }

        _running = true;
        try
        {
            var (macro, sha, problem) = await Task.Run(() => Read(PathOf(file)));
            if (macro is null)
            {
                Message(problem!, problem == "Library.ShortcutMissing" ? key + " (" + file + ")" : file);
                return;
            }

            if (!Idle())
            {
                return;
            }

            if (!index.IsTrusted(file, sha))
            {
                if (!Ask(macro, index.HasConsent(file)))
                {
                    return;
                }

                index.Trust(file, sha);
                Save();
                ticket = StopTicket(); // the consent was given now
            }

            Play(macro, ticket);
        }
        finally
        {
            _running = false;
        }
    }

    private string PathOf(string file) => Path.Combine(Library.Folder, file);

    private static (Macro? Macro, string Sha, string? Problem) Read(string path)
    {
        try
        {
            var macro = AtomicFile.ReadMacro(path, out var sha);
            return (macro, sha, null);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, string.Empty, "Library.ShortcutMissing");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or MacroFormatException)
        {
            return (null, string.Empty, "State.OpenFailed");
        }
    }

    private static string Hash(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
    }

    private void Save()
    {
        try
        {
            if (index.Save())
            {
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // reported below; the shortcut still works until the program is closed
        }

        Message("Library.IndexNotSaved", null);
    }
}
