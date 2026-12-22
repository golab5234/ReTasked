using ReTasked.Core.Format;
using ReTasked.Core.Model;

namespace ReTasked.Core.Storage;

public enum UnsavedAnswer
{
    Save,
    Discard,

    /// <summary>Cancel button, Esc, the close box or Alt+F4: nothing changes.</summary>
    Cancel,
}

public enum SaveFailedAnswer
{
    /// <summary>Pick another folder and try again.</summary>
    OtherFolder,

    /// <summary>Close the message; the emergency copy and the recording in memory stay.</summary>
    Close,
}

/// <summary>The dialogs the save flow needs; the app shows real windows, tests answer with scripts.</summary>
public interface ISaveDialogs
{
    UnsavedAnswer AskUnsaved(string macroName);

    /// <returns>The chosen path, or null when the dialog was cancelled or closed.</returns>
    string? AskSavePath(string suggestedName);

    /// <summary>An existing file would be replaced: true = replace.</summary>
    bool ConfirmOverwrite(string path);

    SaveFailedAnswer SaveFailed(SaveResult result);
}

/// <summary>Keeps the last recording safe: it is in memory and in the history the moment recording ends, and no Cancel path
/// of any dialog drops it. Only an explicit Discard (still in the history) or a successful save clears the unsaved flag.</summary>
public sealed class RecordingKeeper(ISaveDialogs dialogs, MacroSaver saver, RecordingHistory history, DraftStore draft, Func<DateTime> now)
{
    public Macro? Current { get; private set; }

    /// <summary>The current macro was saved to this path; the last value is the SHA-256 of the saved content.</summary>
    public event Action<Macro, string, string?>? Saved;

    public bool Unsaved { get; private set; }

    public string? SavedPath { get; private set; }

    public string? HistoryPath { get; private set; }

    /// <summary>History write problem (the recording is still in memory and in the draft).</summary>
    public string? HistoryError { get; private set; }

    /// <summary>Recording ended: the macro goes to the history first, then the working draft is removed.
    /// False = the history could not be written (the recording is still in memory and in the draft): tell the user.</summary>
    public bool RecordingFinished(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        Current = macro;
        Unsaved = true;
        SavedPath = null;
        _savedStamp = null;
        try
        {
            HistoryPath = history.Add(macro, now());
            HistoryError = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HistoryPath = null;
            HistoryError = e.GetType().Name; // the draft stays as the copy on disk
            return false;
        }

        try
        {
            draft.Clear();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the history has the recording; a leftover draft is overwritten by the next recording
        }

        return true;
    }

    /// <summary>An edit of the current macro: unsaved, and it replaces the history entry of the macro it came from (an edit does not
    /// push older recordings out of the history). An opened file or a macro without an entry gets a new one. False = history write failed.</summary>
    public bool Edited(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        if (HistoryPath is null)
        {
            return RecordingFinished(macro);
        }

        Current = macro;
        Unsaved = true;
        SavedPath = null;
        _savedStamp = null;
        try
        {
            AtomicFile.WriteMacro(HistoryPath, macro);
            HistoryError = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HistoryError = e.GetType().Name;
            return false;
        }
    }

    /// <summary>A macro opened from a file: nothing unsaved, and no history entry of its own.</summary>
    public void Opened(Macro macro, string path)
    {
        Current = macro;
        Unsaved = false;
        SavedPath = path;
        _savedStamp = Stamp(path);
        HistoryPath = null;
    }

    private (DateTime, long)? _savedStamp;

    private static (DateTime, long)? Stamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The file at <paramref name="path"/> is the one this macro was last saved to or opened from, unchanged since.</summary>
    private bool IsOwnFile(string path) =>
        string.Equals(path, SavedPath, StringComparison.OrdinalIgnoreCase) && _savedStamp is { } s && Stamp(path) == s;

    /// <summary>Before a new recording or exit replaces the current one. False = the user cancelled: keep everything as it is.</summary>
    public bool ConfirmReplace()
    {
        if (!Unsaved || Current is null)
        {
            return true;
        }

        return dialogs.AskUnsaved(Current.Name) switch
        {
            UnsavedAnswer.Save => SaveAs(),
            UnsavedAnswer.Discard => true,
            _ => false,
        };
    }

    /// <summary>Save with a path dialog. False when cancelled or failed; the recording stays in memory either way.</summary>
    public bool SaveAs()
    {
        if (Current is null)
        {
            return false;
        }

        while (true)
        {
            var path = dialogs.AskSavePath(AtomicFile.SafeName(Current.Name));
            if (path is null)
            {
                return false;
            }

            // "Farm v1.2": the dialog takes ".2" for an extension and adds nothing; the file must still open as a macro.
            if (!string.Equals(Path.GetExtension(path), MacroFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                path += MacroFormat.FileExtension;
            }

            if (File.Exists(path) && !IsOwnFile(path) && !dialogs.ConfirmOverwrite(path))
            {
                continue;
            }

            var result = saver.Save(Current, path, now());
            if (result.Ok)
            {
                Unsaved = false;
                SavedPath = path;
                _savedStamp = Stamp(path);
                Saved?.Invoke(Current, path, result.Sha256);
                return true;
            }

            if (dialogs.SaveFailed(result) == SaveFailedAnswer.Close)
            {
                return false;
            }
        }
    }
}
