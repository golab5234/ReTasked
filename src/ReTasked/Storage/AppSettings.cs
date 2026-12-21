using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReTasked.Core.Safety;

namespace ReTasked.Storage;

/// <summary>settings.json with a schema version. A corrupt file is kept as settings.json.bak and safe defaults are used
/// (<see cref="RecoveredFromCorruption"/> tells the UI to say so); unknown keys are kept on save.</summary>
public sealed class AppSettings
{
    public const int SchemaVersion = 2;
    private JsonObject _raw = [];

    public bool FirstRecordingWarningShown { get; set; }

    /// <summary>Record clicks only: no keys, no mouse movement (privacy mode).</summary>
    public bool ClicksOnly { get; set; }

    /// <summary>Stop playback when the cursor reaches a screen corner (failsafe). Off lets macros click in corners.</summary>
    public bool CornerStop { get; set; } = true;

    /// <summary>OLED protection of the bar (both on by default).</summary>
    public bool BarDim { get; set; } = true;

    public bool BarHideAtEdge { get; set; } = true;
    public bool BarLabels { get; set; } = true;

    /// <summary>Bar position (physical pixels) per monitor layout key.</summary>
    public Dictionary<string, (int X, int Y)> BarPositions { get; } = new(StringComparer.Ordinal);

    /// <summary>Interface size: S, M or L.</summary>
    public string UiSize { get; set; } = "M";

    /// <summary>Theme: system, light or dark.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Language: system, pl or en.</summary>
    public string Language { get; set; } = "system";

    /// <summary>Mouse recording mode: auto, desktop or game.</summary>
    public string MouseMode { get; set; } = "auto";

    /// <summary>The first-run introduction was finished or skipped.</summary>
    public bool OnboardingDone { get; set; }

    public string UpdateChannel { get; set; } = "off";

    public DateTimeOffset? LastUpdateAttempt { get; set; }

    public int Loops { get; set; } = 1;

    public bool LoopForever { get; set; }

    public int SpeedPermille { get; set; } = 1000;

    /// <summary>Timing randomness: off by default.</summary>
    public bool RandomOn { get; set; }

    public int RandomMs { get; set; } = 20;

    /// <summary>Record, play, stop and the bar commands. Stored as the "hotkeys" object; read on its own, so a bad entry never resets other settings.</summary>
    public HotkeySettings Hotkeys { get; set; } = HotkeySettings.Default;

    /// <summary>The stored hotkeys could not be used as they were (an unreadable entry or a set that breaks the rules).</summary>
    public bool HotkeysRepaired { get; set; }

    public bool RecoveredFromCorruption { get; private set; }

    /// <summary>The file exists but could not be read (locked by another program, no rights): defaults are used and
    /// <see cref="Save"/> leaves the file alone, so the owner's settings are never replaced by defaults.</summary>
    public bool Unreadable { get; private set; }

    private static string? ReadWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException and not FileNotFoundException and not DirectoryNotFoundException or UnauthorizedAccessException)
            {
                if (attempt >= 10)
                {
                    return null;
                }

                Thread.Sleep(100); // an antivirus scan or a sync tool holds the file for a moment
            }
        }
    }

    private static string Pick(string? value, string fallback, params string[] allowed) =>
        value is not null && allowed.Contains(value, StringComparer.Ordinal) ? value : fallback;

    public static AppSettings Load(string path, bool installerOptIn = false)
    {
        var s = new AppSettings { UpdateChannel = installerOptIn ? "stable" : "off" };
        if (!File.Exists(path))
        {
            return s;
        }

        if (ReadWithRetry(path) is not { } text)
        {
            return new AppSettings { UpdateChannel = s.UpdateChannel, Unreadable = true };
        }

        try
        {
            var node = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object");
            s._raw = node;
            s.FirstRecordingWarningShown = node["firstRecordingWarningShown"]?.GetValue<bool>() ?? false;
            s.ClicksOnly = node["clicksOnly"]?.GetValue<bool>() ?? false;
            s.CornerStop = node["cornerStop"]?.GetValue<bool>() ?? true;
            s.BarDim = node["barDim"]?.GetValue<bool>() ?? true;
            s.BarHideAtEdge = node["barHideAtEdge"]?.GetValue<bool>() ?? true;
            s.BarLabels = node["barLabels"]?.GetValue<bool>() ?? s.BarLabels;
            s.UiSize = Pick(node["uiSize"]?.GetValue<string>(), "M", "S", "M", "L");
            s.Theme = Pick(node["theme"]?.GetValue<string>(), "system", "system", "light", "dark");
            s.Language = Pick(node["language"]?.GetValue<string>(), "system", "system", "pl", "en");
            s.MouseMode = Pick(node["mouseMode"]?.GetValue<string>(), "auto", "auto", "desktop", "game");
            s.OnboardingDone = node["onboardingDone"]?.GetValue<bool>() ?? false;
            // Version 1 has no channel. Only the initial choice can come from the installer.
            if (node.ContainsKey("updateChannel"))
            {
                s.UpdateChannel = Pick(node["updateChannel"]?.GetValue<string>(), "off", "stable", "beta");
            }
            s.LastUpdateAttempt = node["lastUpdateAttempt"]?.GetValue<DateTimeOffset>();
            s.Loops = Math.Max(1, node["loops"]?.GetValue<int>() ?? 1);
            s.LoopForever = node["loopForever"]?.GetValue<bool>() ?? false;
            s.SpeedPermille = Math.Clamp(node["speedPermille"]?.GetValue<int>() ?? 1000, 100, 10_000);
            s.RandomOn = node["randomOn"]?.GetValue<bool>() ?? false;
            s.RandomMs = Math.Clamp(node["randomMs"]?.GetValue<int>() ?? 20, 1, 1000);
            if (node.TryGetPropertyValue("hotkeys", out var hotkeys))
            {
                (s.Hotkeys, s.HotkeysRepaired) = hotkeys is JsonObject h ? HotkeyStore.FromJson(h) : (HotkeySettings.Default, hotkeys is not null);
            }

            if (node["barPositions"] is JsonObject positions)
            {
                foreach (var (key, value) in positions)
                {
                    if (value is JsonArray { Count: 2 } xy && xy[0] is JsonValue vx && xy[1] is JsonValue vy && vx.TryGetValue<int>(out var x) && vy.TryGetValue<int>(out var y))
                    {
                        s.BarPositions[key] = (x, y);
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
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
        if (Unreadable)
        {
            return;
        }

        _raw["schemaVersion"] = SchemaVersion;
        _raw["firstRecordingWarningShown"] = FirstRecordingWarningShown;
        _raw["clicksOnly"] = ClicksOnly;
        _raw["cornerStop"] = CornerStop;
        _raw["barDim"] = BarDim;
        _raw["barHideAtEdge"] = BarHideAtEdge;
        _raw["barLabels"] = BarLabels;
        _raw["uiSize"] = UiSize;
        _raw["theme"] = Theme;
        _raw["language"] = Language;
        _raw["mouseMode"] = MouseMode;
        _raw["onboardingDone"] = OnboardingDone;
        _raw["updateChannel"] = UpdateChannel;
        _raw["lastUpdateAttempt"] = LastUpdateAttempt;
        _raw["loops"] = Loops;
        _raw["loopForever"] = LoopForever;
        _raw["speedPermille"] = SpeedPermille;
        _raw["randomOn"] = RandomOn;
        _raw["randomMs"] = RandomMs;
        _raw["hotkeys"] = HotkeyStore.ToJson(Hotkeys);
        var positions = new JsonObject();
        foreach (var (key, (x, y)) in BarPositions)
        {
            positions[key] = new JsonArray(x, y);
        }

        _raw["barPositions"] = positions;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, _raw.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(tmp, path, overwrite: true);
    }
}
