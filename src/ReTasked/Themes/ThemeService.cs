using System.Windows;
using System.Windows.Media;

namespace ReTasked.Themes;

public enum AppTheme
{
    Dark,
    Light,

    /// <summary>Windows high contrast: every colour comes from the system palette (SystemColors).</summary>
    HighContrast,
}

/// <summary>Switches the theme without a restart: copies Dark.* or Light.* from Tokens.xaml into the active Color.* and Brush.* keys
/// that the UI reads through DynamicResource. The accent comes from Windows, with Brand as the fallback.
/// Derived brushes (hover, pressed, selected, text on accent ...) are computed here from those, so every colour stays a token.</summary>
public static class ThemeService
{
    public static readonly string[] ThemedKeys =
    [
        "Surface.Base", "Surface.Raised", "Surface.Overlay", "Stroke.Subtle", "Stroke.Control", "Text.Primary", "Text.Secondary", "Text.Disabled",
        "State.Recording", "State.Playing", "State.Paused", "State.Idle",
    ];

    public static AppTheme Current { get; private set; } = AppTheme.Dark;

    public static void Apply(ResourceDictionary resources, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (theme == AppTheme.HighContrast)
        {
            ApplyHighContrast(resources);
            Current = theme;
            return;
        }

        var prefix = theme == AppTheme.Dark ? "Dark." : "Light.";
        foreach (var key in ThemedKeys)
        {
            Set(resources, key, (Color)resources[prefix + key]);
        }

        var accent = SystemAccent() ?? (Color)resources["Color.Brand"];
        Set(resources, "Accent", accent);
        var dark = theme == AppTheme.Dark;
        var raised = (Color)resources["Color.Surface.Raised"];
        var overlay = (Color)resources["Color.Surface.Overlay"];
        var text = (Color)resources["Color.Text.Primary"];

        // Text on the accent fill (primary button, checked box): white or black, whichever is more readable (at least 4.5:1 either way).
        Set(resources, "OnAccent", Contrast(Colors.White, accent) >= Contrast(Colors.Black, accent) ? Colors.White : Colors.Black);
        // Text on a red or green state fill: the dark surface in the dark theme, white in the light theme (both above 5:1, see M1_041).
        Set(resources, "Bar.OnState", dark ? (Color)resources["Color.Surface.Base"] : Colors.White);
        Set(resources, "Selected", Mix(overlay, accent, dark ? 0.35 : 0.20));
        Set(resources, "OnSelected", text);
        Set(resources, "Bar.GroupFill", raised);
        Set(resources, "Bar.ButtonRest", Colors.Transparent);
        Set(resources, "Bar.PrimaryRest", Mix(raised, text, 0.07));
        Set(resources, "Bar.Hover", Mix(raised, text, 0.14));
        Set(resources, "Bar.Pressed", Mix(raised, text, 0.20));
        Set(resources, "Bar.HoverBorder", Colors.Transparent);
        Set(resources, "Bar.Separator", (Color)resources["Color.Stroke.Subtle"]);
        Current = theme;
    }

    private static void ApplyHighContrast(ResourceDictionary resources)
    {
        // State colours collapse to the text colour: the state is still told apart by its icon and text (never colour alone).
        var text = SystemColors.WindowTextColor;
        var window = SystemColors.WindowColor;
        Set(resources, "Surface.Base", window);
        Set(resources, "Surface.Raised", window);
        Set(resources, "Surface.Overlay", window);
        Set(resources, "Stroke.Subtle", text);
        Set(resources, "Stroke.Control", text);
        Set(resources, "Text.Primary", text);
        Set(resources, "Text.Secondary", text);
        Set(resources, "Text.Disabled", SystemColors.GrayTextColor);
        foreach (var state in new[] { "State.Recording", "State.Playing", "State.Paused", "State.Idle" })
        {
            Set(resources, state, text);
        }

        Set(resources, "Accent", SystemColors.HighlightColor);
        Set(resources, "OnAccent", SystemColors.HighlightTextColor);
        Set(resources, "Bar.OnState", window);
        // Selection and hover are told apart by a frame in the highlight colour (hover) and a bar (selected), not by a fill: a fill in
        // the highlight colour next to window text can be unreadable in some high-contrast themes.
        Set(resources, "Selected", window);
        Set(resources, "OnSelected", text);
        Set(resources, "Bar.GroupFill", window);
        Set(resources, "Bar.ButtonRest", Colors.Transparent);
        Set(resources, "Bar.PrimaryRest", window);
        Set(resources, "Bar.Hover", window);
        Set(resources, "Bar.Pressed", window);
        Set(resources, "Bar.HoverBorder", SystemColors.HighlightColor);
        Set(resources, "Bar.Separator", text);
    }

    public static Color Mix(Color a, Color b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + ((y - x) * t)), 0, 255);
        return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    /// <summary>WCAG contrast ratio of two opaque colours.</summary>
    public static double Contrast(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Lin(c.R)) + (0.7152 * Lin(c.G)) + (0.0722 * Lin(c.B));
    }

    private static void Set(ResourceDictionary resources, string key, Color color)
    {
        resources["Color." + key] = color;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources["Brush." + key] = brush;
    }

    private static Color? SystemAccent()
    {
        try
        {
            var c = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
            return Color.FromArgb(c.A, c.R, c.G, c.B);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TypeLoadException or InvalidCastException)
        {
            return null;
        }
    }
}
