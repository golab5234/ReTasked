using System.Globalization;
using System.Text;

namespace ReTasked.Core.Model;

/// <summary>Types <see cref="Text"/> as Unicode characters, independent of the keyboard layout. A new line ('\n') is sent as the Enter key and
/// a tab as the Tab key. The clipboard is never used.</summary>
public sealed class TypeTextAction(long timeUs, string text) : MacroAction(timeUs)
{
    /// <summary>Longest text of one action, in UTF-16 units.</summary>
    public const int MaxLength = 100_000;

    public string Text { get; } = text;

    /// <summary>Null when the text can be typed, else what is wrong (English, for the file reader).</summary>
    public static string? Problem(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length is 0 or > MaxLength)
        {
            return "its length is out of range";
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsControl(c) && c is not ('\n' or '\t'))
            {
                return "it has a control character";
            }

            if (char.IsSurrogate(c))
            {
                if (i + 1 >= text.Length || !char.IsSurrogatePair(c, text[i + 1]))
                {
                    return "it has half of a character";
                }

                i++;
            }
        }

        return null;
    }

    /// <summary>Windows and old Mac line ends become '\n'.</summary>
    public static string Normalise(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    /// <summary>The text for a preview: line ends and tabs by the name of their key, and every character that shows nothing or changes
    /// the direction of the text as its code, so nothing in a foreign macro is hidden. Cut into pieces of about <paramref name="width"/> characters.</summary>
    public static IEnumerable<string> Visible(string text, int width)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        var line = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n')
            {
                line.Append("<Enter>");
                yield return line.ToString();
                line.Clear();
                continue;
            }

            line.Append(rune.Value == '\t' ? "<Tab>"
                : Hidden(rune) ? "<U+" + rune.Value.ToString("X4", CultureInfo.InvariantCulture) + ">"
                : rune.ToString());
            if (line.Length >= width)
            {
                yield return line.ToString();
                line.Clear();
            }
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    /// <summary>One line with every hidden character shown as its code (names that come from a file).</summary>
    public static string Printable(string text) => string.Concat(Visible(text, int.MaxValue));

    /// <summary>Characters that show nothing (or only change their neighbour) although their category is a letter, a mark or a symbol:
    /// combining grapheme joiner, Hangul fillers, Khmer inherent vowels, blank Braille pattern and variation selectors.</summary>
    private static bool Blank(int c) => c is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0
        or (>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    private static bool Hidden(Rune rune) => Blank(rune.Value) || rune.Value != ' ' && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator or UnicodeCategory.PrivateUse
        or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate;
}
