using System.IO;

namespace ReTasked.Storage;

/// <summary>Every folder the program uses, from the Known Folders API at run time (OneDrive-redirected Documents included).
/// Settings, drafts, history, emergency copies and logs live in LocalAppData\ReTasked; macros in Documents\ReTasked.</summary>
public sealed class AppPaths
{
    public AppPaths(string localRoot, string macrosRoot)
    {
        LocalRoot = localRoot;
        MacrosRoot = macrosRoot;
    }

    public string LocalRoot { get; }

    public string MacrosRoot { get; }

    public string Settings => Path.Combine(LocalRoot, "settings.json");

    /// <summary>Shortcuts and consents of the macros in the library.</summary>
    public string LibraryIndex => Path.Combine(LocalRoot, "library.json");

    public string Drafts => Path.Combine(LocalRoot, "drafts");

    public string History => Path.Combine(LocalRoot, "history");

    public string Emergency => Path.Combine(LocalRoot, "emergency");

    public string Logs => Path.Combine(LocalRoot, "logs");

    public static AppPaths Current() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "ReTasked"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.Create), "ReTasked"));
}
