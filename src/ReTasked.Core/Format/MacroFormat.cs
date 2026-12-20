namespace ReTasked.Core.Format;

/// <summary>Constants of the macro file format (a ZIP container with macro.json first).</summary>
public static class MacroFormat
{
    /// <summary>Recognition string in macro.json; recognition never depends on the file extension.</summary>
    public const string FormatName = "retasked-macro";

    /// <summary>Raised only for incompatible changes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The oldest reader that can open files written by this version.</summary>
    public const int MinReaderVersion = 1;

    public const string FileExtension = ".retask";

    public const string MacroEntry = "macro.json";
}

/// <summary>Limits checked from the ZIP central directory before any entry is opened.</summary>
public sealed record MacroLimits
{
    public static MacroLimits Default { get; } = new();

    public int MaxEntries { get; init; } = 10_000;

    public long MaxMacroJsonBytes { get; init; } = 1L * 1024 * 1024 * 1024;

    public long MaxStreamBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    public long MaxImageBytes { get; init; } = 16L * 1024 * 1024;

    public long MaxTotalBytes { get; init; } = 4L * 1024 * 1024 * 1024;

    public int MaxImageSide { get; init; } = 16_384;
}

/// <summary>The file is not a valid or safe macro file. The message is meant for the user.</summary>
public sealed class MacroFormatException : Exception
{
    public MacroFormatException(string message)
        : base(message)
    {
    }

    public MacroFormatException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
