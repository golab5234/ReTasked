using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReTasked.Core.Format;

/// <summary>Strict typed reads from a JsonObject; every problem becomes a <see cref="MacroFormatException"/>.</summary>
internal static class MacroJson
{
    public static JsonNode Required(JsonObject o, string key) =>
        o[key] ?? throw new MacroFormatException($"macro.json: the value \"{key}\" is missing.");

    public static int ReadInt(JsonObject o, string key) =>
        TryInt(o, key) ?? throw new MacroFormatException($"macro.json: \"{key}\" must be a whole number.");

    public static int? TryInt(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out int i) ? i : null;

    public static long ReadLong(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out long l)
            ? l
            : throw new MacroFormatException($"macro.json: \"{key}\" must be a whole number.");

    public static double ReadDouble(JsonObject o, string key) =>
        TryDouble(o, key) ?? throw new MacroFormatException($"macro.json: \"{key}\" must be a number.");

    public static double? TryDouble(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out double d) && double.IsFinite(d) ? d : null;

    public static bool ReadBool(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? v.GetValue<bool>()
            : throw new MacroFormatException($"macro.json: \"{key}\" must be true or false.");

    public static string ReadString(JsonObject o, string key) =>
        TryString(o, key) ?? throw new MacroFormatException($"macro.json: \"{key}\" must be text.");

    public static string? TryString(JsonObject o, string key) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    public static JsonArray ReadArray(JsonObject o, string key) =>
        o[key] as JsonArray ?? throw new MacroFormatException($"macro.json: \"{key}\" must be a list.");

    public static JsonArray ArrayOrEmpty(JsonObject o, string key) =>
        o[key] is null ? [] : ReadArray(o, key);

    public static JsonObject AsObject(JsonNode? n, string what) =>
        n as JsonObject ?? throw new MacroFormatException($"macro.json: every {what} must be an object.");

    /// <summary>Copies the keys not in <paramref name="known"/>; null when there are none.</summary>
    public static JsonObject? Unknown(JsonObject o, IReadOnlySet<string> known)
    {
        JsonObject? extra = null;
        foreach (var (k, v) in o)
        {
            if (!known.Contains(k))
            {
                extra ??= [];
                extra[k] = v?.DeepClone();
            }
        }

        return extra;
    }
}
