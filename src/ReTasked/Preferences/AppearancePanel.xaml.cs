using System.Windows.Controls;
using ReTasked.Storage;

namespace ReTasked.Preferences;

/// <summary>Each choice is written to the settings at once; the owner of the panel applies and saves them.</summary>
public partial class AppearancePanel : UserControl
{
    private AppSettings? _settings;
    private Action? _apply;

    public AppearancePanel() => InitializeComponent();

    public void ShowSaveFailure() => SaveFailure.Visibility = System.Windows.Visibility.Visible;

    public void Bind(AppSettings settings, Action apply)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(apply);
        _settings = null; // filling the boxes is not a change
        Select(SizeBox, settings.UiSize);
        Select(ThemeBox, settings.Theme == "light" ? "light" : "system");
        Select(LanguageBox, settings.Language);
        Select(ChannelBox, settings.UpdateChannel);
        _settings = settings;
        _apply = apply;
    }

    public void Choose(string size, string theme, string language)
    {
        Select(SizeBox, size);
        Select(ThemeBox, theme);
        Select(LanguageBox, language);
    }

    private static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag);

    private static string? Chosen(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private void OnChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settings is not { } s || Chosen(SizeBox) is not { } size || Chosen(ThemeBox) is not { } theme || Chosen(LanguageBox) is not { } language)
        {
            return;
        }

        // "dark" is shown as the default item; a stored "dark" stays until another theme is chosen.
        theme = theme == "system" && s.Theme == "dark" ? "dark" : theme;
        (s.UiSize, s.Theme, s.Language) = (size, theme, language);
        if (sender == ChannelBox)
        {
            s.UpdateChannel = Chosen(ChannelBox) ?? "off";
        }
        SaveFailure.Visibility = System.Windows.Visibility.Collapsed;
        _apply?.Invoke();
    }
}
