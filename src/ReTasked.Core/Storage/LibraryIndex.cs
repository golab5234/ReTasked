using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReTasked.Core.Safety;

namespace ReTasked.Core.Storage;

/// <summary>The settings of the macro library (library.json, next to settings.json): the global shortcut of a macro and the SHA-256 of
/// the file content the user approved for playing. Nothing of this is in the macro file, so a foreign file can bring neither.
/// Entries are keyed by the file name inside the macro folder. Not thread-safe: used on the UI thread.</summary>
public sealed class LibraryIndex
{
    public const int SchemaVersion = 1;
    private readonly string _path;
    private readonly Dictionary<string, Hotkey> _shortcuts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _approved = new(StringComparer.OrdinalIgnoreCase);
    private JsonObject _raw = [];

    private LibraryIndex(string path) => _path = path;

    /// <summary>The file was damaged (kept as library.json.bak) or had entries that cannot be used.</summary>
    public bool Repaired { get; private set; }

    /// <summary>The file exists but could not be read: <see cref="Save"/> leaves it alone.</summary>
    public bool Unreadable { get; private set; }

    public IReadOnlyList<(string File, Hotkey Key)> Shortcuts =>
        [.. _shortcuts.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Select(s => (s.Key, s.Value))];

    public Hotkey? ShortcutOf(string file) => _shortcuts.TryGetValue(file, out var key) ? key : null;

    public string? FileOf(Hotkey key) => _shortcuts.Where(s => s.Value == key).Select(s => s.Key).FirstOrDefault();

    public void SetShortcut(string file, Hotkey? key)
    {
        if (key is { } k)
        {
            _shortcuts[file] = k;
        }
        else
        {
            _shortcuts.Remove(file);
        }
    }

    /// <summary>The user approved this exact content (a macro recorded and saved here, or accepted in the preview).</summary>
    public void Trust(string file, string sha256) => _approved[file] = sha256;

    /// <summary>Some content of this file was approved before (maybe not the content it has now).</summary>
    public bool HasConsent(string file) => _approved.ContainsKey(file);

    public bool IsTrusted(string file, string sha256) =>
        sha256.Length == 64 && _approved.TryGetValue(file, out var approved) && string.Equals(approved, sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>The library renamed a file: the shortcut moves, and the consent only when it covered the content before the rename.</summary>
    public void Renamed(string oldFile, string newFile, string oldSha256, string newSha256)
    {
        var trusted = IsTrusted(oldFile, oldSha256);
        var key = ShortcutOf(oldFile);
        Remove(oldFile);
        SetShortcut(newFile, key);
        if (trusted)
        {
            Trust(newFile, newSha256);
        }
        else
        {
            _approved.Remove(newFile);
        }
    }

    public void Remove(string file)
    {
        _shortcuts.Remove(file);
        _approved.Remove(file);
    }

    public static LibraryIndex Load(string path)
    {
        var index = new LibraryIndex(path);
        if (!File.Exists(path))
        {
            return index;
        }

        if (Read(path) is not { } text)
        {
            index.Unreadable = true;
            return index;
        }

        try
        {
            index._raw = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object");
            index.ReadEntries();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            index = new LibraryIndex(path) { Repaired = true };
            try
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException)
            {
                // an empty index is used either way
            }
        }

        return index;
    }

    /// <summary>False when nothing was written (see <see cref="Unreadable"/>). IO problems are thrown.</summary>
    public bool Save()
    {
        if (Unreadable)
        {
            return false;
        }

        var shortcuts = new JsonObject();
        foreach (var (file, key) in Shortcuts)
        {
            shortcuts[file] = HotkeyText.Format(key);
        }

        var approved = new JsonObject();
        foreach (var (file, sha) in _approved.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase))
        {
            approved[file] = sha;
        }

        _raw["schemaVersion"] = SchemaVersion;
        _raw["shortcuts"] = shortcuts;
        _raw["approved"] = approved;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, _raw.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, _path, overwrite: true);
        return true;
    }

    private void ReadEntries()
    {
        foreach (var (file, value) in _raw["shortcuts"] as JsonObject ?? [])
        {
            if (IsFileName(file) && Text(value) is { } text && HotkeyText.Parse(text) is { } key
                && HotkeyRules.KeyProblem(HotkeyCommand.Play, key) is null && FileOf(key) is null)
            {
                _shortcuts[file] = key;
            }
            else
            {
                Repaired = true;
            }
        }

        foreach (var (file, value) in _raw["approved"] as JsonObject ?? [])
        {
            if (IsFileName(file) && Text(value) is { Length: 64 } sha && sha.All(char.IsAsciiHexDigit))
            {
                _approved[file] = sha;
            }
            else
            {
                Repaired = true;
            }
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool IsFileName(string s) =>
        s.EndsWith(MacroLibrary.Extension, StringComparison.OrdinalIgnoreCase) && s == Path.GetFileName(s) && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static string? Read(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 10)
                {
                    return null;
                }

                Thread.Sleep(100); // an antivirus scan or a sync tool holds the file for a moment
            }
        }
    }
}
