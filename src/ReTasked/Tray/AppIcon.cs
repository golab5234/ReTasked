using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReTasked.Platform.Shell;

namespace ReTasked.Tray;

/// <summary>The app icon drawn from Icons.xaml (play triangle in a loop arrow, Brand violet) at any pixel size.</summary>
public static class AppIcon
{
    public static IconHandle CreateHandle(ResourceDictionary resources, int size)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var brand = new SolidColorBrush((Color)resources["Color.Brand"]);
        var pen = new Pen(brand, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 16.0, size / 16.0));
            dc.DrawGeometry(null, pen, (Geometry)resources["Icon.App.Loop"]);
            dc.DrawGeometry(brand, null, (Geometry)resources["Icon.App.Play"]);
            dc.Pop();
        }

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var pixels = new byte[size * size * 4];
        bmp.CopyPixels(pixels, size * 4, 0);
        return IconHandle.FromBgra(size, size, pixels);
    }
}
