using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>WPF draws a text selection over the text unless the app opts out; a solid selection then hides the text.</summary>
public class SelectedTextTests
{
    private const string Switch = "Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering";

    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.HighContrast)]
    public void M1_041_Selected_text_is_readable(AppTheme theme)
    {
        var resources = ThemeResources.Create(theme);
        var accent = ((SolidColorBrush)resources["Brush.Accent"]).Color;
        var onAccent = ((SolidColorBrush)resources["Brush.OnAccent"]).Color;
        var box = new TextBox { Text = "HHHHHH", Width = 200, IsInactiveSelectionHighlightEnabled = true };
        var w = new Window { Resources = resources, Content = box, Width = 320, Height = 160, ShowInTaskbar = false };
        w.Show();
        try
        {
            w.Activate();
            Keyboard.Focus(box);
            box.SelectAll();
            w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var image = Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(w, 0), 2, 2);
            Snapshot.SavePng(image, Path.Combine(Repo.Artifacts("ui"), "selected-text-" + theme.ToString().ToLowerInvariant() + ".png"));

            Assert.True(Count(image, accent) > 500, "the selection is not drawn");
            Assert.True(Count(image, onAccent, Selection(box, w)) > 200, "the selected text is not visible");
        }
        finally
        {
            w.Close();
        }
    }

    [Fact]
    public void M1_041_App_draws_the_selection_behind_the_text()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReTasked.runtimeconfig.json")));
        var options = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");
        Assert.True(options.TryGetProperty(Switch, out var value), "the switch is missing from ReTasked.runtimeconfig.json");
        Assert.False(value.GetBoolean());
    }

    /// <summary>The selected characters in image pixels (scale 2).</summary>
    private static Int32Rect Selection(TextBox box, Window w)
    {
        var root = (Visual)VisualTreeHelper.GetChild(w, 0);
        var a = box.TranslatePoint(box.GetRectFromCharacterIndex(0).TopLeft, (UIElement)root);
        var b = box.TranslatePoint(box.GetRectFromCharacterIndex(box.Text.Length).BottomRight, (UIElement)root);
        return new Int32Rect((int)(a.X * 2), (int)(a.Y * 2), (int)((b.X - a.X) * 2), (int)((b.Y - a.Y) * 2));
    }

    private static int Count(BitmapSource image, Color c, Int32Rect? area = null)
    {
        var r = area ?? new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight);
        var px = new byte[r.Width * r.Height * 4];
        image.CopyPixels(r, px, r.Width * 4, 0);
        var n = 0;
        for (var i = 0; i < px.Length; i += 4)
        {
            if (Math.Abs(px[i] - c.B) < 40 && Math.Abs(px[i + 1] - c.G) < 40 && Math.Abs(px[i + 2] - c.R) < 40)
            {
                n++;
            }
        }

        return n;
    }
}
