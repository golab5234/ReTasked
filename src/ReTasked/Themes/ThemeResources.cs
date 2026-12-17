using System.Windows;

namespace ReTasked.Themes;

/// <summary>The app's resource dictionaries (tokens, icons, styles) as one dictionary, for windows hosted without App (UI snapshot tests).</summary>
public static class ThemeResources
{
    public static readonly string[] Dictionaries = ["Themes/Tokens.xaml", "Themes/Icons.xaml", "Themes/Styles.xaml"];

    public static ResourceDictionary Create(AppTheme theme)
    {
        var root = new ResourceDictionary();
        foreach (var d in Dictionaries)
        {
            // LoadComponent works without an Application instance (a pack:// Source would need the pack scheme registered)
            root.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/ReTasked;component/" + d, UriKind.Relative)));
        }

        ThemeService.Apply(root, theme);
        return root;
    }
}
