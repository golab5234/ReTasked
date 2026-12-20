using System.Globalization;
using System.Runtime.InteropServices;
using ReTasked.Core.Model;
using ReTasked.Platform.Input;
using ReTasked.Localization;
using ReTasked.Platform.Shell;
using ReTasked.Smoke;
using ReTasked.Themes;
using ReTasked.Tray;
using ReTasked.Notifications;
using Xunit;

namespace ReTasked.Tests;

public partial class AppTests
{
    [Fact]
    public void M2_007_Foreign_keys_must_match_the_scan_code_sent_to_Windows()
    {
        Assert.False(SendInputSink.KeysMatchLayout([new KeyAction(0, 65, 0x5B, true, true)], 0));
        Assert.False(SendInputSink.KeysMatchLayout([new KeyAction(0, 65, 0x3E, false, true)], 0));
        Assert.True(SendInputSink.KeysMatchLayout([new KeyAction(0, 0x73, 0x3E, false, true),
            new KeyAction(1, 0x11, 0x1D, true, false), new KeyAction(2, 65, 0, false, true)], 0));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void M2_018_Always_keep_a_notice_and_use_the_overlay_in_games_or_if_the_tray_fails(bool game, bool visible, bool balloon)
    {
        var routes = new List<string>();
        INotifier notifier = new NotificationRouter(() => game, _ => { routes.Add("balloon"); return visible; },
            _ => routes.Add("overlay"), _ => routes.Add("panel"));
        notifier.Notify("State.Done");
        Assert.Equal("panel", routes[0]);
        Assert.Equal(balloon ? "balloon" : "overlay", routes[^1]);
        Assert.Equal(!game, routes.Contains("balloon"));
    }

    [Fact]
    public void M1_040_Smoke_folder_argument_is_parsed()
    {
        Assert.Equal(@"C:\out", SmokeRunner.ParseFolder(["--smoke", @"C:\out"]));
        Assert.Null(SmokeRunner.ParseFolder([]));
        Assert.Throws<ArgumentException>(() => SmokeRunner.ParseFolder(["--smoke"]));
    }

    [Fact]
    public void M2_003_Polish_and_English_strings_have_the_same_keys()
    {
        var en = Loc.Load(Loc.EnglishResource);
        var pl = Loc.Load(Loc.PolishResource);
        Assert.Equal(en.Keys.Order(StringComparer.Ordinal), pl.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Zako\u0144cz", pl["Tray.Exit"]);
        Assert.Equal("Exit", en["Tray.Exit"]);
    }

    [Fact]
    public void M2_003_Ui_culture_selects_the_language()
    {
        var previous = Loc.Culture;
        try
        {
            Loc.Culture = new CultureInfo("pl-PL");
            Assert.Equal("Gotowy", Loc.Get("State.Ready"));
            Loc.Culture = new CultureInfo("de-DE");
            Assert.Equal("Ready", Loc.Get("State.Ready"));
            Assert.Equal("[No.Such.Key]", Loc.Get("No.Such.Key"));
        }
        finally
        {
            Loc.Culture = previous;
        }
    }

    [WpfFact]
    public void M2_019_Tray_activation_restores_the_minimized_bar_in_every_mode()
    {
        var resources = ThemeResources.Create(AppTheme.Dark);
        using var tray = new TrayHost();
        Assert.True(tray.Create(resources, "ReTasked test", temporary: true));
        var bar = new MainWindow(resources);
        bar.Show();
        try
        {
            tray.ShowRequested += (_, _) => bar.WindowState = System.Windows.WindowState.Normal;
            foreach (var mode in Enum.GetValues<Input.SessionMode>())
            {
                tray.SetState(mode, mode.ToString(), resources);
                bar.WindowState = System.Windows.WindowState.Minimized;
                SendMessageW(tray.Hwnd, 0x8001, 0, 0x0401);
                Assert.Equal(System.Windows.WindowState.Normal, bar.WindowState);
                Assert.True(tray.Visible);
            }
        }
        finally { bar.Close(); }
    }

    [WpfFact]
    public void M2_005_TaskbarCreated_adds_the_tray_icon_again()
    {
        using var tray = new TrayHost();
        Assert.True(tray.Create(ThemeResources.Create(AppTheme.Dark), "ReTasked test", temporary: true));
        Assert.True(tray.Visible);

        SendMessageW(tray.Hwnd, NotifyIcon.TaskbarCreatedMessage, 0, 0); // what Explorer broadcasts after a restart

        Assert.Equal(1, tray.ReaddCount);
        Assert.True(tray.Visible);
        SendMessageW(tray.Hwnd, NotifyIcon.TaskbarCreatedMessage, 0, 0);
        Assert.Equal(2, tray.ReaddCount);
        Assert.True(tray.Visible);
    }

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [Fact]
    public void M2_015_Appearance_resolves_theme_and_language()
    {
        Assert.Equal(AppTheme.Dark, Appearance.ResolveTheme("system", highContrast: false));
        Assert.Equal(AppTheme.Light, Appearance.ResolveTheme("light", highContrast: false));
        Assert.Equal(AppTheme.HighContrast, Appearance.ResolveTheme("light", highContrast: true));
        var system = new CultureInfo("de-DE");
        Assert.Equal("pl", Appearance.ResolveCulture("pl", system).Name);
        Assert.Same(system, Appearance.ResolveCulture("system", system));
    }

    [WpfFact]
    public void M2_015_Xaml_strings_follow_a_language_change_without_a_restart()
    {
        var previous = Loc.Culture;
        try
        {
            Loc.Culture = new CultureInfo("en");
            var text = new System.Windows.Controls.TextBlock();
            System.Windows.Data.BindingOperations.SetBinding(
                text,
                System.Windows.Controls.TextBlock.TextProperty,
                new System.Windows.Data.Binding("[State.Ready]") { Source = LocSource.Instance });
            Assert.Equal("Ready", text.Text);
            Loc.Culture = new CultureInfo("pl");
            Assert.Equal("Gotowy", text.Text);
        }
        finally
        {
            Loc.Culture = previous;
        }
    }

}
