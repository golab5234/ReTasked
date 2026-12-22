using System.Windows;
using ReTasked.Localization;
using ReTasked.Storage;
using ReTasked.Updates;

namespace ReTasked.Preferences;

public partial class SettingsWindow : Window
{
    public event EventHandler? RepairRequested;
    public event EventHandler? OpenReleaseRequested;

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
        // The shortcut page fits the screen: it scrolls on small work areas and at large sizes.
        HotkeysPage.MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height * 0.7);
        Deactivated += (_, _) => Hotkeys.EndCapture();
        Closing += (_, _) => Hotkeys.EndCapture();
    }

    /// <summary>The Shortcuts page, connected to the running program (see <see cref="HotkeysPanel.Bind"/>).</summary>
    public void BindHotkeys(Core.Safety.HotkeySettings keys, bool repaired, Func<Core.Safety.HotkeySettings, IReadOnlyList<Platform.Safety.HotkeyRegistration>?> apply,
        Action<bool> suspend, Func<bool> idle, Func<IReadOnlyList<(string File, Core.Safety.Hotkey Key)>>? macros = null) => Hotkeys.Bind(keys, repaired, apply, suspend, idle, macros);

    /// <summary>Opens a page: false = appearance, true = shortcuts.</summary>
    public void ShowPage(bool hotkeys)
    {
        HotkeysTab.IsChecked = hotkeys;
        AppearanceTab.IsChecked = !hotkeys;
    }

    private void OnPage(object sender, RoutedEventArgs e)
    {
        if (HotkeysPage is null || AppearancePage is null)
        {
            return; // during InitializeComponent
        }

        var hotkeys = HotkeysTab.IsChecked == true;
        Hotkeys.EndCapture();
        HotkeysPage.Visibility = hotkeys ? Visibility.Visible : Visibility.Collapsed;
        AppearancePage.Visibility = hotkeys ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ShowRelease(ReleaseNotice? notice)
    {
        ReleasePanel.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        ReleaseTitle.Text = notice is null ? "" : $"ReTasked {notice.Version}";
        Notes.Text = notice?.Notes ?? "";
    }

    public void ShowNotice(string key, bool repair)
    {
        NoticePanel.Visibility = Visibility.Visible;
        NoticeText.Text = Loc.Get(key);
        RepairButton.Visibility = repair ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenRelease(object sender, RoutedEventArgs e) => OpenReleaseRequested?.Invoke(this, EventArgs.Empty);

    private void OnRepair(object sender, RoutedEventArgs e) => RepairRequested?.Invoke(this, EventArgs.Empty);

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
