using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReTasked.Smoke;

/// <summary>Renders an element to a PNG with RenderTargetBitmap at the element's DPI.</summary>
public static class Snapshot
{
    public static BitmapSource Render(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
        }

        var dpi = VisualTreeHelper.GetDpi(element);
        return Render(element, dpi.DpiScaleX, dpi.DpiScaleY);
    }

    /// <summary>Renders at a chosen scale (1.5 = 150 %), as Windows scaling would draw it.</summary>
    public static BitmapSource Render(FrameworkElement element, double scaleX, double scaleY)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
        }

        var bmp = new RenderTargetBitmap(
            (int)Math.Ceiling(element.ActualWidth * scaleX),
            (int)Math.Ceiling(element.ActualHeight * scaleY),
            96 * scaleX,
            96 * scaleY,
            PixelFormats.Pbgra32);
        bmp.Render(element);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
