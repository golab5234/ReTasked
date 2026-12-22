using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Format;
using ReTasked.Core.Storage;
using ReTasked.Diagnostics;
using ReTasked.Localization;

namespace ReTasked.Library;

/// <summary>The macro library: search, open, rename, duplicate, delete (to the .trash folder, never a hard delete) and import of .rec files.
/// Opening goes through the app's normal open path, so a macro from the library is still untrusted until previewed.</summary>
public partial class LibraryWindow : Window
{
    private readonly MacroLibrary _library;
    private readonly Action<string> _open;
    private readonly Action _importRec;
    private readonly MacroShortcuts _shortcuts;

    public LibraryWindow(MacroLibrary library, Action<string> open, Action importRec, MacroShortcuts? shortcuts = null, ResourceDictionary? themeResources = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(importRec);
        _library = library;
        _open = open;
        _importRec = importRec;
        _shortcuts = shortcuts ?? new MacroShortcuts(LibraryIndex.Load(Path.Combine(library.Folder, "library.json")), library);
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        Refresh();
    }

    /// <summary>Entries shown for a search text (case-insensitive substring of the name); an empty text shows all.</summary>
    public static IReadOnlyList<LibraryEntry> Filter(IEnumerable<LibraryEntry> entries, string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? [.. entries]
            : [.. entries.Where(e => e.Name.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase))];

    public void Refresh()
    {
        List<LibraryEntry> all;
        try
        {
            all = [.. _library.List()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            all = [];
        }

        var shown = Filter(all, SearchBox.Text);
        // A shortcut whose file is gone stays visible, so it can be seen and removed.
        var missing = _shortcuts.Missing;
        var lost = Filter(missing.Select(f => new LibraryEntry(Path.GetFileNameWithoutExtension(f), Path.Combine(_library.Folder, f), default, 0)), SearchBox.Text);
        List.ItemsSource = shown.Select(e => new Row(e, _shortcuts.Of(Path.GetFileName(e.Path))?.ToString(), Missing: false))
            .Concat(lost.Select(e => new Row(e, _shortcuts.Of(Path.GetFileName(e.Path))?.ToString(), Missing: true))).ToList();
        ShortcutNotice.Text = missing.Count > 0 ? Loc.Get("Library.MissingNotice") : string.Empty;
        ShortcutNotice.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = string.Format(CultureInfo.CurrentCulture, Loc.Get("Library.Count"), shown.Count, all.Count);
        OnSelectionChanged(this, null!);
    }

    private Row? Selected => List.SelectedItem as Row;

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShortcutBtn.IsEnabled = Selected is not null;
        var any = Selected is { Missing: false };
        OpenBtn.IsEnabled = any;
        RenameBtn.IsEnabled = any;
        DuplicateBtn.IsEnabled = any;
        DeleteBtn.IsEnabled = any;
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (Selected is { Missing: false } row)
        {
            _open(row.Entry.Path);
        }
    }

    private void OnShortcut(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row)
        {
            new ShortcutWindow(_shortcuts, Path.GetFileName(row.Entry.Path)) { Owner = this }.ShowDialog();
            Refresh();
        }
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row)
        {
            return;
        }

        var prompt = new PromptWindow(Loc.Get("Library.Rename"), Loc.Get("Library.NewName"), row.Entry.Name) { Owner = this };
        if (prompt.ShowDialog() == true)
        {
            Run(() => _shortcuts.Rename(row.Entry.Path, prompt.Value));
        }
    }

    private void OnDuplicate(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row)
        {
            Run(() => _library.Duplicate(row.Entry.Path));
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row)
        {
            return;
        }

        var text = string.Format(CultureInfo.CurrentCulture, Loc.Get("Library.DeleteAsk"), row.Entry.Name);
        if (row.Shortcut is not null)
        {
            text += Environment.NewLine + Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Loc.Get("Library.DeleteShortcut"), row.Shortcut);
        }

        if (MessageWindow.Show(this, text, Loc.Get("Library.Delete"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
        {
            Run(() => _shortcuts.Delete(row.Entry.Path));
        }
    }

    private void OnImportRec(object sender, RoutedEventArgs e) => _importRec();

    private void OnFolder(object sender, RoutedEventArgs e) => Run(() =>
    {
        Directory.CreateDirectory(_library.Folder);
        using var p = Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _library.Folder + "\"") { UseShellExecute = true });
    });

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or MacroFormatException or System.ComponentModel.Win32Exception)
        {
            MessageWindow.Show(this, Loc.Get("Library.Failed"), Loc.Get("Library.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Refresh();
    }

    private sealed record Row(LibraryEntry Entry, string? Shortcut, bool Missing)
    {
        public string Name => Entry.Name;

        public string Modified => Missing ? Loc.Get("Library.FileMissing") : Entry.ModifiedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        public string SizeText => Missing ? string.Empty : (Math.Max(1, (Entry.Size + 1023) / 1024)).ToString(CultureInfo.CurrentCulture) + " KB";

        /// <summary>What a screen reader says for the row.</summary>
        public override string ToString() => string.Join(", ", new[] { Name, Shortcut, Modified, SizeText }.Where(s => !string.IsNullOrEmpty(s)));
    }
}
