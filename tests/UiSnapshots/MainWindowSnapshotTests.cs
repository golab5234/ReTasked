using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReTasked.Localization;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Renders the main window in both themes to artifacts/ui (never a CI pixel gate: rendering differs between machines).</summary>
public class MainWindowSnapshotTests
{
    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void M1_041_Main_window_renders_to_png_in_each_theme(AppTheme theme)
    {
        var resources = ThemeResources.Create(theme);
        var window = new MainWindow(resources);
        var bitmap = Snapshot.Render(window.SnapshotRoot);

        var path = Path.Combine(Repo.Artifacts("ui"), "main-window-" + theme.ToString().ToLowerInvariant() + ".png");
        Snapshot.SavePng(bitmap, path);

        Assert.True(new FileInfo(path).Length > 0);
        var pixels = Pixels(bitmap);
        Assert.True(pixels.Distinct().Count() >= 3, "the PNG is blank");
        var surface = (Color)resources["Color.Surface.Base"];
        Assert.Equal(Bgra(surface), pixels[(bitmap.PixelWidth * 2) + 2]); // a corner pixel is the window surface of this theme
        window.Close();
    }

    /// <summary>The bar with the Advanced panel open, at 100/150/250 % in every theme, for the ui-review skill.</summary>
    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.HighContrast)]
    public void M1_020_Bar_renders_at_each_scale_and_theme(AppTheme theme)
    {
        var window = new MainWindow(ThemeResources.Create(theme));
        window.ShowAdvancedForSnapshot();
        foreach (var scale in new[] { 1.0, 1.5, 2.5 })
        {
            var bitmap = Snapshot.Render(window.SnapshotRoot, scale, scale);
            var path = Path.Combine(Repo.Artifacts("ui"), "bar-" + theme.ToString().ToLowerInvariant() + "-" + (int)(scale * 100) + ".png");
            Snapshot.SavePng(bitmap, path);
            Assert.True(Pixels(bitmap).Distinct().Count() >= 3, "the PNG is blank");
        }

        window.Close();
    }
    [Fact]
    public void M1_041_No_resource_key_is_missing()
    {
        var keys = ResourceKeys();
        Assert.NotEmpty(keys);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var resources = ThemeResources.Create(AppTheme.Light);
                var missing = keys.Where(k => resources[k] is null).ToList();
                Assert.True(missing.Count == 0, "missing resource keys: " + string.Join(", ", missing));
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    [Fact]
    public void M1_041_Every_ui_string_key_exists_in_both_languages()
    {
        var used = Regex.Matches(File.ReadAllText(Repo.Source("src/ReTasked/MainWindow.xaml")), @"\{l:Tr ([\w.]+)\}").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(used);
        var en = Loc.Load(Loc.EnglishResource);
        var pl = Loc.Load(Loc.PolishResource);
        Assert.All(used, k => Assert.True(en.ContainsKey(k) && pl.ContainsKey(k), "missing string " + k));
    }

    private static List<string> ResourceKeys()
    {
        var files = new[] { "src/ReTasked/MainWindow.xaml", "src/ReTasked/Themes/Styles.xaml", "src/ReTasked/Themes/Tokens.xaml" };
        return files
            .SelectMany(f => Regex.Matches(File.ReadAllText(Repo.Source(f)), @"\{(?:Dynamic|Static)Resource ([\w.]+)\}").Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
    }

    private static uint[] Pixels(BitmapSource b)
    {
        var px = new uint[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    private static uint Bgra(Color c) => ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
}
