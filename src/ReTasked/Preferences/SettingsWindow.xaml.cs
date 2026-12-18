using System.Windows;
using ReTasked.Storage;

namespace ReTasked.Preferences;

public partial class SettingsWindow : Window
{
    /// <param name="settings">Changed in place by each choice.</param>
    /// <param name="apply">Applies the look and saves the settings.</param>
    /// <param name="themeResources">Only for hosting without App (UI snapshot tests).</param>
    public SettingsWindow(AppSettings settings, Action apply, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        Appearance.Bind(settings, apply);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
