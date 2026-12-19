using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ReTasked.Storage;

namespace ReTasked.Themes;

/// <summary>Theme, interface size and language from the settings. The theme "system" is the default look: dark with the Windows
/// accent colour. Windows high contrast wins over every choice.</summary>
public static class Appearance
{
    /// <summary>ScaleTransform of the chosen size; windows, menus and tooltips read it through DynamicResource.</summary>
    public const string ScaleKey = "Ui.Scale";

    public static AppTheme ResolveTheme(string theme, bool highContrast) =>
        highContrast ? AppTheme.HighContrast : theme == "light" ? AppTheme.Light : AppTheme.Dark;

    public static CultureInfo ResolveCulture(string language, CultureInfo system) =>
        language is "pl" or "en" ? CultureInfo.GetCultureInfo(language) : system;

    public static void Apply(ResourceDictionary resources, AppSettings settings, bool highContrast)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(settings);
        ThemeService.Apply(resources, ResolveTheme(settings.Theme, highContrast));
        var factor = (double)resources["Scale." + settings.UiSize];
        var scale = new ScaleTransform(factor, factor);
        scale.Freeze();
        resources[ScaleKey] = scale;
    }
}
