using System.Globalization;
using System.Xml.Linq;
using Xunit;

namespace ReTasked.Tests;

/// <summary>WCAG AA: text and state colours are at least 4.5:1 on Surface.Base and Surface.Raised in both themes (read from Tokens.xaml).</summary>
public class TokenContrastTests
{
    private static readonly string[] Foregrounds = ["Text.Primary", "Text.Secondary", "State.Recording", "State.Playing", "State.Paused", "State.Idle"];
    private static readonly string[] Surfaces = ["Surface.Base", "Surface.Raised"];

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void M1_041_Token_contrast_AA(string theme)
    {
        var colors = ReadColors();
        var failures = new List<string>();
        foreach (var fg in Foregrounds)
        {
            foreach (var bg in Surfaces)
            {
                var ratio = Contrast(colors[theme + "." + fg], colors[theme + "." + bg]);
                if (ratio < 4.5)
                {
                    failures.Add($"{theme} {fg} on {bg}: {ratio:F2}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public void M1_041_Active_tokens_start_as_the_dark_theme()
    {
        var colors = ReadColors();
        foreach (var key in colors.Keys.Where(k => k.StartsWith("Dark.", StringComparison.Ordinal)))
        {
            Assert.Equal(colors[key], colors["Color." + key["Dark.".Length..]]);
        }
    }

    private static Dictionary<string, (byte R, byte G, byte B)> ReadColors()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(Repo.Source("src/ReTasked/Themes/Tokens.xaml"));
        return doc.Root!.Elements().Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => (string)e.Attribute(x + "Key")!, e => Parse(e.Value.Trim()));
    }

    private static (byte, byte, byte) Parse(string hex) =>
        (byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
         byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
         byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static double Contrast((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((byte R, byte G, byte B) c) => (0.2126 * Lin(c.R)) + (0.7152 * Lin(c.G)) + (0.0722 * Lin(c.B));

    private static double Lin(byte v)
    {
        var s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }
}
