using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ReTasked.Core.Model;

namespace ReTasked.Core.Format;

/// <summary>Reads a macro file, assuming it is HOSTILE: in memory only (never extracted), whitelisted entry names,
/// limits from the central directory checked before any entry is opened, actual sizes bounded by the declared ones,
/// PNG header checked, SHA-256 of every stream and image compared with the manifest.</summary>
public static partial class MacroReader
{
    private const string Damaged = "The file is damaged or is not a ReTasked macro.";
    private const string TooLarge = "The file is too large to open on this computer.";

    public static Macro Read(Stream input, MacroLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanSeek || !input.CanRead)
        {
            throw new ArgumentException("The macro stream must be readable and seekable.", nameof(input));
        }

        try
        {
            return ReadCore(input, limits ?? MacroLimits.Default);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or JsonException or NotSupportedException
            or ArgumentException or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw new MacroFormatException(Damaged, e);
        }
        catch (OutOfMemoryException e)
        {
            // A file within the limits that still does not fit in memory (a hostile file or a small PC): refused, the program keeps running.
            throw new MacroFormatException(TooLarge, e);
        }
    }

    [GeneratedRegex(@"^(macro\.json|streams/ev-[0-9]{4}\.bin|images/[0-9a-f]{64}\.png)$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedName();

    private static Macro ReadCore(Stream input, MacroLimits limits)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var entries = zip.Entries;
        if (entries.Count > limits.MaxEntries)
        {
            throw new MacroFormatException($"The file has too many entries ({entries.Count}; the limit is {limits.MaxEntries}).");
        }

        if (entries.Count == 0 || entries[0].FullName != MacroFormat.MacroEntry)
        {
            throw new MacroFormatException("macro.json must be the first entry of a macro file.");
        }

        CheckNamesAndSizes(entries, limits);

        var json = ReadBounded(entries[0]);
        var (root, actions) = ParseRoot(json);
        var macro = BuildMacro(root, json, actions);
        ReadBinaries(entries, root, macro, limits);
        return macro;
    }

    private static void CheckNamesAndSizes(IReadOnlyList<ZipArchiveEntry> entries, MacroLimits limits)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in entries)
        {
            var name = e.FullName;
            if (name.Contains("..", StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal)
                || name.Contains(':', StringComparison.Ordinal) || name.StartsWith('/') || !AllowedName().IsMatch(name))
            {
                throw new MacroFormatException("The file contains an entry name that is not allowed: " + Printable(name));
            }

            if (!seen.Add(name))
            {
                throw new MacroFormatException("The file contains a duplicate entry: " + name);
            }

            var limit = name == MacroFormat.MacroEntry ? limits.MaxMacroJsonBytes
                : name.StartsWith("streams/", StringComparison.Ordinal) ? Math.Min(limits.MaxStreamBytes, Array.MaxLength)
                : limits.MaxImageBytes;
            if (e.Length > limit || e.Length < 0)
            {
                throw new MacroFormatException($"The entry {name} is too large ({e.Length} bytes; the limit is {limit}).");
            }

            total += e.Length;
            if (total > limits.MaxTotalBytes)
            {
                throw new MacroFormatException($"The file is too large in total (the limit is {limits.MaxTotalBytes} bytes).");
            }
        }
    }

    private const int MaxDepth = 64;

    /// <summary>The header keys become a small tree; the actions list stays as a byte range parsed one action at a time
    /// (a tree of a long recording would need many times the file size in memory).</summary>
    private static (JsonObject Root, Range Actions) ParseRoot(ReadOnlyMemory<byte> json)
    {
        var reader = new Utf8JsonReader(json.Span, new JsonReaderOptions { MaxDepth = MaxDepth });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new MacroFormatException("macro.json must contain an object.");
        }

        var root = new JsonObject();
        Range? actions = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString()!;
            reader.Read();
            if (name == "actions" && reader.TokenType == JsonTokenType.StartArray && actions is null && !root.ContainsKey(name))
            {
                var start = (int)reader.TokenStartIndex;
                reader.Skip();
                actions = start..(int)reader.BytesConsumed;
            }
            else if (name == "actions" && (actions is not null || root.ContainsKey(name)))
            {
                throw new MacroFormatException("macro.json: duplicate key actions.");
            }
            else
            {
                root.Add(name, JsonNode.Parse(ref reader)); // a duplicate key throws ArgumentException: a damaged file
            }
        }

        if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
        {
            throw new MacroFormatException(Damaged);
        }

        if (MacroJson.TryString(root, "format") != MacroFormat.FormatName)
        {
            throw new MacroFormatException(Damaged);
        }

        var minReader = MacroJson.ReadInt(root, "minReaderVersion");
        if (minReader > MacroFormat.CurrentVersion)
        {
            throw new MacroFormatException($"This macro needs a newer version of ReTasked (format reader {minReader}).");
        }

        if (actions is { } range && MacroJson.ReadInt(root, "formatVersion") < MacroFormat.CurrentVersion)
        {
            // An older format: migrations work on the whole tree.
            root["actions"] = JsonNode.Parse(json.Span[range], documentOptions: new JsonDocumentOptions { MaxDepth = MaxDepth - 1 });
            actions = null;
        }

        MacroMigrations.Upgrade(root, MacroMigrations.Chain);
        return (root, actions ?? default);
    }

    /// <summary>Calls <paramref name="each"/> with every action of the list, each parsed as its own small tree.</summary>
    private static void ForEachAction(JsonObject root, ReadOnlyMemory<byte> json, Range actions, Action<JsonNode?> each)
    {
        if (actions.Equals(default(Range)))
        {
            foreach (var a in MacroJson.ReadArray(root, "actions"))
            {
                each(a);
            }

            return;
        }

        var reader = new Utf8JsonReader(json.Span[actions], new JsonReaderOptions { MaxDepth = MaxDepth - 1 });
        reader.Read(); // the list itself
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            each(JsonNode.Parse(ref reader));
        }
    }

    private static Macro BuildMacro(JsonObject root, ReadOnlyMemory<byte> json, Range actions)
    {
        var macro = new Macro { Name = root["name"] is null ? string.Empty : MacroJson.ReadString(root, "name") };
        foreach (var c in MacroJson.ArrayOrEmpty(root, "capabilities"))
        {
            macro.Capabilities.Add(c is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : throw new MacroFormatException("macro.json: capabilities must be text."));
        }

        var monitors = MacroJson.ArrayOrEmpty(root, "monitors").Select(n => ReadMonitor(MacroJson.AsObject(n, "monitor"))).ToList();
        var windows = MacroJson.ArrayOrEmpty(root, "windows").Select(n => ReadWindow(MacroJson.AsObject(n, "window"))).ToList();
        ForEachAction(root, json, actions, a =>
        {
            var action = ActionCodec.FromJson(MacroJson.AsObject(a, "action"), monitors, windows);
            if (macro.Actions.Count > 0 && action.TimeUs < macro.Actions[^1].TimeUs)
            {
                throw new MacroFormatException("macro.json: action times must not decrease.");
            }

            macro.Actions.Add(action);
        });

        foreach (var (k, v) in root)
        {
            if (!MacroWriter.HeaderKeys.Contains(k))
            {
                macro.Extra[k] = v?.DeepClone();
            }
        }

        return macro;
    }

    private static WindowRef ReadWindow(JsonObject o)
    {
        var w = new WindowRef(Text("title"), Text("class"), Text("process"), MacroJson.ReadInt(o, "w"), MacroJson.ReadInt(o, "h"), MacroJson.ReadInt(o, "dpi"));
        return w.Problem() is { } problem ? throw new MacroFormatException("macro.json: a window is invalid: " + problem + ".") : w;

        string Text(string key)
        {
            try
            {
                return MacroJson.ReadString(o, key);
            }
            catch (InvalidOperationException e)
            {
                throw new MacroFormatException("macro.json: a window has a damaged name.", e);
            }
        }
    }

    internal static MonitorInfo ReadMonitor(JsonObject o)
    {
        var w = MacroJson.ReadInt(o, "w");
        var h = MacroJson.ReadInt(o, "h");
        var dpi = MacroJson.ReadInt(o, "dpi");
        if (w <= 0 || h <= 0 || dpi is < 48 or > 960)
        {
            throw new MacroFormatException("macro.json: a monitor has invalid size or DPI.");
        }

        return new MonitorInfo(MacroJson.ReadString(o, "id"), new PixelRect(MacroJson.ReadInt(o, "x"), MacroJson.ReadInt(o, "y"), w, h), dpi, MacroJson.ReadBool(o, "primary"));
    }

    private static void ReadBinaries(IReadOnlyList<ZipArchiveEntry> entries, JsonObject root, Macro macro, MacroLimits limits)
    {
        var manifest = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { "streams", "images" })
        {
            foreach (var n in MacroJson.ArrayOrEmpty(root, key))
            {
                var o = MacroJson.AsObject(n, "manifest entry");
                var name = MacroJson.ReadString(o, "name");
                var prefix = key + "/";
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || !AllowedName().IsMatch(name) || !manifest.TryAdd(name, MacroJson.ReadString(o, "sha256")))
                {
                    throw new MacroFormatException("macro.json: invalid or duplicate manifest entry " + Printable(name));
                }
            }
        }

        foreach (var e in entries.Skip(1))
        {
            if (!manifest.Remove(e.FullName, out var expected))
            {
                throw new MacroFormatException("The entry " + e.FullName + " is not listed in macro.json.");
            }

            var data = ReadBounded(e).ToArray();
            var isImage = e.FullName.StartsWith("images/", StringComparison.Ordinal);
            if (isImage)
            {
                CheckPng(data, limits);
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(data));
            var hashFromName = isImage ? e.FullName["images/".Length..^".png".Length] : actual;
            if (!string.Equals(actual, expected, StringComparison.Ordinal) || actual != hashFromName)
            {
                throw new MacroFormatException("The SHA-256 of " + e.FullName + " does not match: the file is damaged.");
            }

            if (isImage)
            {
                macro.Images[actual] = data;
            }
            else
            {
                macro.Streams[e.FullName] = data;
            }
        }

        if (manifest.Count > 0)
        {
            throw new MacroFormatException("The entry " + manifest.Keys.First() + " listed in macro.json is missing.");
        }
    }

    /// <summary>Signature and IHDR only (never decodes): 13-byte IHDR first, sides 1..MaxImageSide.</summary>
    private static void CheckPng(byte[] d, MacroLimits limits)
    {
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (d.Length < 33 || !d.AsSpan(0, 8).SequenceEqual(sig) || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(8)) != 13
            || !d.AsSpan(12, 4).SequenceEqual("IHDR"u8))
        {
            throw new MacroFormatException("An image is not a valid PNG file.");
        }

        var w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(16));
        var h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(20));
        if (w == 0 || h == 0 || w > limits.MaxImageSide || h > limits.MaxImageSide)
        {
            throw new MacroFormatException($"An image has PNG dimensions out of range ({w} x {h}).");
        }
    }

    /// <summary>Reads an entry, never more than its declared size, growing the buffer only with real data.</summary>
    private static ReadOnlyMemory<byte> ReadBounded(ZipArchiveEntry e)
    {
        var declared = e.Length;
        using var s = e.Open();
        using var ms = new MemoryStream((int)Math.Min(declared, 1 << 20));
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            total += n;
            if (total > declared)
            {
                throw new MacroFormatException("The entry " + e.FullName + " is larger than declared: the file is damaged.");
            }

            ms.Write(buf, 0, n);
        }

        if (total != declared)
        {
            throw new MacroFormatException("The entry " + e.FullName + " is shorter than declared: the file is damaged.");
        }

        return ms.GetBuffer().AsMemory(0, (int)ms.Length); // no second copy of a large macro.json
    }

    private static string Printable(string s) => new([.. s.Take(80).Select(c => c is >= ' ' and <= '~' ? c : '?')]);
}
