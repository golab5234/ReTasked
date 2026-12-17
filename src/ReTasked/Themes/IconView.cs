using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ReTasked.Themes;

/// <summary>One icon of the own set (Icons.xaml, 16 x 16 grid): drawn with the inherited Foreground, one stroke width, round caps and joins,
/// scaled to Width/Height so every icon of the bar has the same size (token Bar.Icon) and the same visual weight at any DPI.
/// <see cref="Filled"/> icons (record, play, stop) are solid shapes.</summary>
public sealed class IconView : FrameworkElement
{
    public const double Grid = 16;
    public const double StrokeUnits = 1.3;

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(IconView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(IconView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(IconView), new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public bool Filled
    {
        get => (bool)GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsNaN(Width) ? Grid : 0, double.IsNaN(Height) ? Grid : 0);

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Data is not { } geometry || Foreground is not { } brush)
        {
            return;
        }

        var scale = Math.Min(ActualWidth, ActualHeight) / Grid;
        if (scale <= 0)
        {
            return;
        }

        var pen = new Pen(brush, StrokeUnits) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        drawingContext.PushTransform(new TranslateTransform((ActualWidth - (Grid * scale)) / 2, (ActualHeight - (Grid * scale)) / 2));
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawGeometry(Filled ? brush : null, pen, geometry);
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
