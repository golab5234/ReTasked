using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReTasked.Storage;

/// <summary>settings.json with a schema version. A corrupt file is kept as settings.json.bak and safe defaults are used
/// (<see cref="RecoveredFromCorruption"/> tells the UI to say so); unknown keys are kept on save.</summary>
public sealed class AppSettings
{
    public const int SchemaVersion = 1;
    private JsonObject _raw = [];

    public bool FirstRecordingWarningShown { get; set; }

    /// <summary>Record clicks only: no keys, no mouse movement (privacy mode).</summary>
    public bool ClicksOnly { get; set; }

    public bool RecoveredFromCorruption { get; private set; }

    public static AppSettings Load(string path)
    {
        var s = new AppSettings();
        if (!File.Exists(path))
        {
            return s;
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException("not an object");
            s._raw = node;
            s.FirstRecordingWarningShown = node["firstRecordingWarningShown"]?.GetValue<bool>() ?? false;
            s.ClicksOnly = node["clicksOnly"]?.GetValue<bool>() ?? false;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException)
            {
                // the defaults are used either way
            }

            s = new AppSettings { RecoveredFromCorruption = true };
        }

        return s;
    }

    public void Save(string path)
    {
        _raw["schemaVersion"] = SchemaVersion;
        _raw["firstRecordingWarningShown"] = FirstRecordingWarningShown;
        _raw["clicksOnly"] = ClicksOnly;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, _raw.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }
}
