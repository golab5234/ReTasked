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
