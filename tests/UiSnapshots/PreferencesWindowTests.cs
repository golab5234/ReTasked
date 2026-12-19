using System.IO;
using System.Windows;
using System.Windows.Threading;
using ReTasked.Core.Safety;
using ReTasked.Localization;
using ReTasked.Platform.Safety;
using ReTasked.Preferences;
using ReTasked.Smoke;
using ReTasked.Storage;
using ReTasked.Themes;
using ReTasked.Updates;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Settings window and first-run introduction, rendered to artifacts/ui/settings-*.png and intro-*.png.</summary>
public class PreferencesWindowTests
{
    private static readonly HotkeyRegistration[] Hotkeys =
    [
        new(HotkeyCommand.Record, new Hotkey(Hotkey.VkF10), true, 0, null),
        new(HotkeyCommand.EmergencyStop, new Hotkey(Hotkey.VkF12), false, 1409, "Steam"),
    ];

    private static void Snap(Window window, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        Snapshot.SavePng(Snapshot.Render((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(window, 0)), Path.Combine(Repo.Artifacts("ui"), name));
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.HighContrast)]
    public void M2_009_Channel_and_notifications_are_accessible_in_settings(AppTheme theme)
    {
        var previous = Loc.Culture;
        Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo(theme == AppTheme.Light ? "en" : "pl");
        var settings = new AppSettings();
        var window = new SettingsWindow(settings, () => { }, ThemeResources.Create(theme));
        try
        {
            window.Show();
            var panel = (AppearancePanel)window.FindName("Appearance");
            var channel = (System.Windows.Controls.ComboBox)panel.FindName("ChannelBox");
            channel.SelectedIndex = 2;
            Assert.Equal("beta", settings.UpdateChannel);
            var repaired = false;
            window.RepairRequested += (_, _) => repaired = true;
            window.ShowNotice("State.Blocked", true);
            window.ShowRelease(new ReleaseNotice(new Version(1, 2, 3), "ReTasked 1.2.3 - Release notes"));
            var opened = 0;
            window.OpenReleaseRequested += (_, _) => opened++;
            Snap(window, "notifications-" + theme + ".png");
            Assert.Equal(0, opened);
            var open = (System.Windows.Controls.Button)window.FindName("OpenReleaseButton");
            open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(1, opened);
            var button = (System.Windows.Controls.Button)window.FindName("RepairButton");
            Assert.True(button.IsVisible);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(repaired);
            window.ShowRelease(null);
            Assert.False(((FrameworkElement)window.FindName("ReleasePanel")).IsVisible);
        }
        finally
        {
            window.Close();
            Loc.Culture = previous;
        }
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void M2_015_Settings_window_writes_each_choice(AppTheme theme)
    {
        var settings = new AppSettings();
        var applied = 0;
        var window = new SettingsWindow(settings, () => applied++, ThemeResources.Create(theme));
        try
        {
            window.Show();
            Assert.Equal(0, applied); // filling the boxes is not a change
            Snap(window, "settings-" + theme + ".png");
            var panel = (AppearancePanel)window.FindName("Appearance");
            panel.Choose("L", "light", "en");
            Assert.Equal(("L", "light", "en"), (settings.UiSize, settings.Theme, settings.Language));
            Assert.True(applied > 0);
        }
        finally
        {
            window.Close();
        }
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void M2_016_Introduction_has_three_skippable_steps_and_counts_conflicts(AppTheme theme)
    {
        var settings = new AppSettings { MouseMode = "desktop" };
        var closed = false;
        var window = new OnboardingWindow(settings, Hotkeys, () => { }, () => { }, ThemeResources.Create(theme));
        window.Closed += (_, _) => closed = true;
        try
        {
            window.Show();
            Assert.Equal(1, window.Step);
            Assert.Equal(1, window.Conflicts);
            for (var step = 1; step <= OnboardingWindow.Steps; step++)
            {
                window.ShowStep(step);
                Snap(window, "intro-" + step + "-" + theme + ".png");
            }

            window.ShowStep(99);
            Assert.Equal(OnboardingWindow.Steps, window.Step);
            var skipButton = (System.Windows.Controls.Button)window.FindName("SkipButton");
            skipButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(closed);
            Assert.Equal("desktop", settings.MouseMode);
        }
        finally
        {
            window.Close();
        }
    }
}
