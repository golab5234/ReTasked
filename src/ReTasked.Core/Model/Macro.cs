using System.Text.Json.Nodes;

namespace ReTasked.Core.Model;

/// <summary>A macro in memory: the header, the action list and the binary entries of the file.</summary>
public sealed class Macro
{
    public string Name { get; set; } = string.Empty;

    public List<string> Capabilities { get; } = [];

    public List<MacroAction> Actions { get; } = [];

    /// <summary>Raw input streams by entry name (<c>streams/ev-0001.bin</c>).</summary>
    public SortedDictionary<string, byte[]> Streams { get; } = new(StringComparer.Ordinal);

    /// <summary>PNG images by the lower-case SHA-256 hex of their content.</summary>
    public SortedDictionary<string, byte[]> Images { get; } = new(StringComparer.Ordinal);

    /// <summary>Header keys this version does not know; written back unchanged.</summary>
    public JsonObject Extra { get; } = [];

    /// <summary>True when an unknown action is marked critical: such a macro can be opened and saved, never played.</summary>
    public bool HasCriticalUnknown => Actions.Any(a => a is UnknownAction { Critical: true });
}
