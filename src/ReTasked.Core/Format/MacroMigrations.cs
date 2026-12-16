using System.Text.Json.Nodes;

namespace ReTasked.Core.Format;

/// <summary>One step that upgrades macro.json from <see cref="FromVersion"/> to FromVersion + 1, working on the raw JSON tree.</summary>
public sealed record MacroMigration(int FromVersion, Action<JsonObject> Apply);

/// <summary>Runs migrations on macro.json before it is mapped to the model. Every schema change adds a step and a frozen fixture test.</summary>
public static class MacroMigrations
{
    /// <summary>The production chain. Empty: version 1 is the first format version.</summary>
    public static IReadOnlyList<MacroMigration> Chain { get; } = [];

    public static void Upgrade(JsonObject root, IReadOnlyList<MacroMigration> chain)
    {
        var version = MacroJson.ReadInt(root, "formatVersion");
        if (version >= MacroFormat.CurrentVersion)
        {
            return;
        }

        while (version < MacroFormat.CurrentVersion)
        {
            var step = chain.FirstOrDefault(m => m.FromVersion == version)
                ?? throw new MacroFormatException($"This file uses format version {version}, which this version of ReTasked cannot upgrade.");
            step.Apply(root);
            version++;
        }

        root["formatVersion"] = version;
        root["minReaderVersion"] = MacroFormat.MinReaderVersion;
    }
}
