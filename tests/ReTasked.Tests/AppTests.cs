using System.Globalization;
using System.Runtime.InteropServices;
using ReTasked.Localization;
using ReTasked.Platform.Shell;
using ReTasked.Smoke;
using ReTasked.Themes;
using ReTasked.Tray;
using Xunit;

namespace ReTasked.Tests;

public partial class AppTests
{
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
    public void M2_005_TaskbarCreated_adds_the_tray_icon_again()
    {
        using var tray = new TrayHost();
        Assert.True(tray.Create(ThemeResources.Create(AppTheme.Dark), "ReTasked test"));
        Assert.True(tray.Visible);

        SendMessageW(tray.Hwnd, NotifyIcon.TaskbarCreatedMessage, 0, 0); // what Explorer broadcasts after a restart

        Assert.Equal(1, tray.ReaddCount);
        Assert.True(tray.Visible);
    }

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);
}
