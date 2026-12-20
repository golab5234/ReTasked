using ReTasked.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using ReTasked.Core.Storage;
using ReTasked.Localization;

namespace ReTasked.Storage;

/// <summary>The real dialogs of the save flow. Closing any of them (X, Esc, Alt+F4) counts as Cancel.</summary>
public sealed class WpfSaveDialogs(Func<Window?> owner, string macrosFolder, ResourceDictionary? themeResources = null) : ISaveDialogs
{
    public UnsavedAnswer AskUnsaved(string macroName) => Ask(Format("Save.Unsaved", macroName), MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
    {
        MessageBoxResult.Yes => UnsavedAnswer.Save,
        MessageBoxResult.No => UnsavedAnswer.Discard,
        _ => UnsavedAnswer.Cancel,
    };

    public string? AskSavePath(string suggestedName)
    {
        try
        {
            Directory.CreateDirectory(macrosFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the dialog still opens; the user can pick any folder
        }

        var dialog = new SaveFileDialog
        {
            Title = Loc.Get("Save.Title"),
            Filter = Loc.Get("Save.Filter"),
            DefaultExt = ".retask",
            AddExtension = true,
            FileName = AtomicFile.UniqueName(macrosFolder, suggestedName),
            InitialDirectory = macrosFolder,
            OverwritePrompt = false, // the flow asks itself, so every answer is handled the same way
        };
        return dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
    }

    // Enter keeps the existing file: replacing it needs a deliberate Yes.
    public bool ConfirmOverwrite(string path) =>
        Ask(Format("Save.Overwrite", Path.GetFileName(path)), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public SaveFailedAnswer SaveFailed(SaveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var where = result.EmergencyPath ?? Loc.Get("Save.NoEmergency");
        var key = result.Error == SaveError.AccessDenied ? "Save.FailedAccess" : "Save.FailedIo";
        return Ask(Format(key, where), MessageBoxButton.YesNo, MessageBoxImage.Error) == MessageBoxResult.Yes ? SaveFailedAnswer.OtherFolder : SaveFailedAnswer.Close;
    }

    private static string Format(string key, string arg) => string.Format(CultureInfo.CurrentCulture, Loc.Get(key), arg);

    private MessageBoxResult Ask(string text, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult = MessageBoxResult.Cancel) =>
        owner() is { IsVisible: true } w
            ? MessageWindow.Show(w, text, Loc.Get("App.Title"), buttons, image, defaultResult, themeResources)
            : MessageWindow.Show(null, text, Loc.Get("App.Title"), buttons, image, defaultResult, themeResources);
}
