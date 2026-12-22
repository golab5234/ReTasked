namespace ReTasked.Core.Model;

/// <summary>The window mouse positions belong to: what identifies it, and the size of its inside (client area, physical pixels) and the
/// scale of its monitor when the position was recorded.</summary>
public sealed record WindowRef(string Title, string ClassName, string Process, int Width, int Height, int Dpi)
{
    public const int MaxTitle = 1024;
    public const int MaxName = 300;
    public const int MaxSide = 65_535;

    /// <summary>The same window, whatever its size.</summary>
    public bool SameWindow(WindowRef other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Title == other.Title && SameProgram(other.ClassName, other.Process);
    }

    /// <summary>A window of the same kind in the same program; its title may be another one.</summary>
    public bool SameProgram(string className, string process) =>
        ClassName == className && string.Equals(Process, process, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null when the values are in range, else what is wrong (English, for the file reader).</summary>
    public string? Problem() =>
        Title.Length > MaxTitle || ClassName.Length is 0 or > MaxName || Process.Length > MaxName ? "a name is empty or too long"
        : Width is < 1 or > MaxSide || Height is < 1 or > MaxSide ? "its size is out of range"
        : Dpi is < 48 or > 960 ? "its scale is out of range"
        : null;

    /// <summary>For a message on the bar: a long title is cut.</summary>
    public string ShortName => Title.Length <= 60 ? ToString() : (this with { Title = Title[..57] + "..." }).ToString();

    public override string ToString() => $"\"{TypeTextAction.Printable(Title)}\" ({TypeTextAction.Printable(Process)})";
}

/// <summary>A position in pixels from the top-left corner of the inside of a window. It may lie outside (title bar, menu): then it is
/// negative or larger than the window.</summary>
public sealed record WindowPoint(WindowRef Window, int X, int Y)
{
    public const int MaxOffset = 100_000;

    public bool Inside => X >= 0 && Y >= 0 && X < Window.Width && Y < Window.Height;
}
