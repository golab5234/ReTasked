using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ReTasked.Core.Model;

namespace ReTasked.Core.Format;

/// <summary>Writes a macro file: macro.json first (fixed key order, one action per line), then streams, then images.</summary>
public static class MacroWriter
{
    private static readonly DateTimeOffset FixedTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static readonly HashSet<string> HeaderKeys =
        ["format", "formatVersion", "minReaderVersion", "name", "capabilities", "monitors", "windows", "streams", "images", "actions"];

    public static void Write(Macro macro, Stream output)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentNullException.ThrowIfNull(output);
        var json = BuildMacroJson(macro);
        if (json.Length > MacroLimits.Default.MaxMacroJsonBytes)
        {
            throw new IOException("The macro is too long to be saved as one file."); // never write what the reader refuses
        }

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(zip, MacroFormat.MacroEntry, json, CompressionLevel.Optimal);
        foreach (var (name, data) in macro.Streams)
        {
            WriteEntry(zip, name, data, CompressionLevel.Optimal);
        }

        foreach (var (hash, data) in macro.Images)
        {
            WriteEntry(zip, ImageName(hash), data, CompressionLevel.NoCompression);
        }
    }

    internal static string ImageName(string hash) => "images/" + hash + ".png";

    internal static byte[] BuildMacroJson(Macro macro)
    {
        var monitors = new List<MonitorInfo>();
        int IndexOf(MonitorInfo m)
        {
            var i = monitors.IndexOf(m);
            if (i < 0)
            {
                monitors.Add(m);
                i = monitors.Count - 1;
            }

            return i;
        }

        var windows = new List<WindowRef>();
        var windowIndex = new Dictionary<WindowRef, int>();
        int IndexOfWindow(WindowRef w)
        {
            if (!windowIndex.TryGetValue(w, out var i))
            {
                i = windows.Count;
                windows.Add(w);
                windowIndex.Add(w, i);
            }

            return i;
        }

        var actions = macro.Actions.Select(a => ActionCodec.ToJson(a, IndexOf, IndexOfWindow).ToJsonString()).ToList();

        var sb = new StringBuilder();
        sb.Append("{\n");
        Line(sb, "format", JsonValue.Create(MacroFormat.FormatName));
        Line(sb, "formatVersion", JsonValue.Create(MacroFormat.CurrentVersion));
        Line(sb, "minReaderVersion", JsonValue.Create(MacroFormat.MinReaderVersion));
        Line(sb, "name", JsonValue.Create(macro.Name));
        Line(sb, "capabilities", new JsonArray([.. macro.Capabilities.Select(c => (JsonNode?)JsonValue.Create(c))]));
        List(sb, "monitors", monitors.Select(MonitorJson).ToList());
        if (windows.Count > 0)
        {
            List(sb, "windows", windows.Select(WindowJson).ToList());
        }

        List(sb, "streams", macro.Streams.Select(s => Manifest(s.Key, s.Value)).ToList());
        List(sb, "images", macro.Images.Select(i => Manifest(ImageName(i.Key), i.Value)).ToList());
        foreach (var (k, v) in macro.Extra)
        {
            if (!HeaderKeys.Contains(k))
            {
                Line(sb, k, v);
            }
        }

        sb.Append("  \"actions\": ");
        AppendItems(sb, actions);
        sb.Append("\n}\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string MonitorJson(MonitorInfo m) => new JsonObject
    {
        ["id"] = m.Id,
        ["x"] = m.Bounds.X,
        ["y"] = m.Bounds.Y,
        ["w"] = m.Bounds.Width,
        ["h"] = m.Bounds.Height,
        ["dpi"] = m.Dpi,
        ["primary"] = m.Primary,
    }.ToJsonString();

    private static string WindowJson(WindowRef w) => new JsonObject
    {
        ["title"] = w.Title,
        ["class"] = w.ClassName,
        ["process"] = w.Process,
        ["w"] = w.Width,
        ["h"] = w.Height,
        ["dpi"] = w.Dpi,
    }.ToJsonString();

    private static string Manifest(string name, byte[] data) =>
        new JsonObject { ["name"] = name, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(data)) }.ToJsonString();

    private static void Line(StringBuilder sb, string key, JsonNode? value) =>
        sb.Append("  ").Append(JsonValue.Create(key).ToJsonString()).Append(": ").Append(value is null ? "null" : value.ToJsonString()).Append(",\n");

    private static void List(StringBuilder sb, string key, List<string> items)
    {
        sb.Append("  \"").Append(key).Append("\": ");
        AppendItems(sb, items);
        sb.Append(",\n");
    }

    private static void AppendItems(StringBuilder sb, List<string> items)
    {
        if (items.Count == 0)
        {
            sb.Append("[]");
            return;
        }

        sb.Append("[\n");
        for (var i = 0; i < items.Count; i++)
        {
            sb.Append("    ").Append(items[i]).Append(i + 1 < items.Count ? ",\n" : "\n");
        }

        sb.Append("  ]");
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] data, CompressionLevel level)
    {
        var entry = zip.CreateEntry(name, level);
        entry.LastWriteTime = FixedTime; // reproducible files: the same macro always gives the same bytes
        using var s = entry.Open();
        s.Write(data);
    }
}
