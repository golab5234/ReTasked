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
        Assert.Equal(Bgra(surface), pixels[(bitmap.PixelWidth * 4) + (bitmap.PixelWidth / 2)]); // a pixel inside the rounded bar frame, in its padding, is the surface of this theme
        window.Close();
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl", 1.0)]
    [InlineData(AppTheme.Light, "en", 1.5)]
    [InlineData(AppTheme.HighContrast, "pl", 2.5)]
    public void M2_018_Overlay_keeps_the_recording_indicator_and_shows_the_full_message(AppTheme theme, string language, double scale)
    {
        var previous = Loc.Culture;
        Loc.Culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        var window = new MainWindow(ThemeResources.Create(theme));
        try
        {
            window.ShowStateForSnapshot("recording");
            window.Show();
            window.UpdateLayout();
            var before = Platform.Shell.BarNative.WindowRect(window.Handle);
            window.ShowOverlay("Updates.Available");
            var overlay = Assert.Single(window.OwnedWindows.Cast<System.Windows.Window>());
            overlay.UpdateLayout();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
            const uint transparentNoActivate = 0x20 | 0x08000000;
            Assert.Equal(transparentNoActivate, Platform.Shell.BarNative.ExStyle(hwnd) & transparentNoActivate);
            Assert.Equal(before, Platform.Shell.BarNative.WindowRect(window.Handle));
            var notice = (System.Windows.Controls.TextBlock)overlay.FindName("OverlayNotice");
            Assert.True(notice.IsVisible);
            Assert.Equal(Loc.Get("Updates.Available"), notice.Text);
            Assert.Equal(Loc.Get("State.Recording"), ((System.Windows.Controls.TextBlock)window.FindName("StateText")).Text);
            Snapshot.SavePng(Snapshot.Render((System.Windows.FrameworkElement)overlay.Content, scale, scale), Path.Combine(Repo.Artifacts("ui"), $"overlay-{theme}.png"));
        }
        finally
        {
            window.Close();
            Loc.Culture = previous;
        }
    }

    private static readonly string[] BarStates = ["ready", "icons", "recording", "playing", "disabled", "advanced"];

    /// <summary>The bar in six states (ready, icons only, recording, playing, disabled, Advanced panel open) one under another, at 100/150/250 % in every theme,
    /// in Polish (bar-dark-100.png) and English (bar-dark-100-en.png), for the ui-review skill.</summary>
    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Dark, "en")]
    [InlineData(AppTheme.Light, "pl")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "pl")]
    [InlineData(AppTheme.HighContrast, "en")]
    public void M1_020_Bar_renders_at_each_scale_and_theme(AppTheme theme, string language)
    {
        var previous = Loc.Culture;
        Loc.Culture = new System.Globalization.CultureInfo(language);
        try
        {
            foreach (var scale in new[] { 1.0, 1.5, 2.5 })
            {
                var frames = new List<(string Name, BitmapSource Image)>();
                foreach (var state in BarStates)
                {
                    var window = new MainWindow(ThemeResources.Create(theme));
                    window.ShowStateForSnapshot(state == "advanced" ? "ready" : state);
                    if (state == "advanced")
                    {
                        window.ShowAdvancedForSnapshot();
                    }

                    frames.Add((state, Snapshot.Render(window.SnapshotRoot, scale, scale)));
                    window.Close();
                }

                var name = "bar-" + theme.ToString().ToLowerInvariant() + "-" + (int)(scale * 100) + (language == "pl" ? string.Empty : "-" + language);
                var sheet = Sheet(frames, theme, scale);
                Snapshot.SavePng(sheet, Path.Combine(Repo.Artifacts("ui"), name + ".png"));
                Assert.True(Pixels(sheet).Distinct().Count() >= 3, "the PNG is blank");
            }
        }
        finally
        {
            Loc.Culture = previous;
        }
    }

    /// <summary>The states one under another with a caption each, on a neutral backdrop, so one PNG shows all of them.</summary>
    private static BitmapSource Sheet(List<(string Name, BitmapSource Image)> frames, AppTheme theme, double scale)
    {
        var width = frames.Max(f => f.Image.PixelWidth) + (int)(24 * scale);
        var captionH = (int)(20 * scale);
        var gap = (int)(12 * scale);
        var height = frames.Sum(f => f.Image.PixelHeight + captionH + gap) + gap;
        var back = theme == AppTheme.Light ? Color.FromRgb(0xDD, 0xDB, 0xE3) : Color.FromRgb(0x0B, 0x0B, 0x0E);
        var text = theme == AppTheme.Light ? Brushes.DimGray : Brushes.Gainsboro;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(back), null, new System.Windows.Rect(0, 0, width, height));
            var y = (double)gap;
            foreach (var (name, image) in frames)
            {
                var caption = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11 * scale, text, 1);
                dc.DrawText(caption, new System.Windows.Point(12 * scale, y));
                y += captionH;
                dc.DrawImage(image, new System.Windows.Rect(12 * scale, y, image.PixelWidth, image.PixelHeight));
                y += image.PixelHeight + gap;
            }
        }

        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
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
