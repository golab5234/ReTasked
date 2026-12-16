using System.Windows;
using System.Windows.Media;

namespace ReTasked.Themes;

public enum AppTheme
{
    Dark,
    Light,
}

/// <summary>Switches the theme without a restart: copies Dark.* or Light.* from Tokens.xaml into the active Color.* and Brush.* keys
/// that the UI reads through DynamicResource. The accent comes from Windows, with Brand as the fallback.</summary>
public static class ThemeService
{
    public static readonly string[] ThemedKeys =
    [
        "Surface.Base", "Surface.Raised", "Surface.Overlay", "Stroke.Subtle", "Text.Primary", "Text.Secondary", "Text.Disabled",
        "State.Recording", "State.Playing", "State.Paused", "State.Idle",
    ];

    public static AppTheme Current { get; private set; } = AppTheme.Dark;

    public static void Apply(ResourceDictionary resources, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var prefix = theme == AppTheme.Dark ? "Dark." : "Light.";
        foreach (var key in ThemedKeys)
        {
            var color = (Color)resources[prefix + key];
            Set(resources, key, color);
        }

        Set(resources, "Accent", SystemAccent() ?? (Color)resources["Color.Brand"]);
        Current = theme;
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
