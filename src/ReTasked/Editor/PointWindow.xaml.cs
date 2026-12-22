using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using ReTasked.Core.Model;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Shell;

namespace ReTasked.Editor;

/// <summary>Covers one monitor while the user points at a place. It takes the click itself, so the program below does not get it.</summary>
public partial class PointWindow : Window
{
    private readonly PixelRect _bounds;
    private readonly Action<PixelPoint?> _done;
    private PixelPoint? _at;
    private bool _right;

    public PointWindow(PixelRect bounds, Action<PixelPoint?> done, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null) { Resources.MergedDictionaries.Add(themeResources); }
        InitializeComponent();
        _bounds = bounds;
        _done = done;
    }

    /// <summary>Covers every monitor and calls <paramref name="done"/> once: with the clicked pixel, or with null after Esc, the right button
    /// or the returned action. All covers are gone by then.</summary>
    public static Action Open(ResourceDictionary? themeResources, Action<PixelPoint?> done)
    {
        var open = new List<PointWindow>();
        var over = false;
        void End(PixelPoint? at)
        {
            if (over) { return; }
            over = true;
            foreach (var w in open.ToArray()) { w.Close(); }
            done(at);
        }

        var cursor = BarNative.Cursor();
        foreach (var monitor in Win32MonitorSource.Current().Monitors)
        {
            var w = new PointWindow(monitor.Bounds, End, themeResources);
            w.Closed += (_, _) =>
            {
                open.Remove(w);
                End(null); // Alt+F4
            };
            open.Add(w);
        }

        foreach (var w in open) { w.Show(); }
        (open.FirstOrDefault(w => w._bounds.Contains(cursor.X, cursor.Y)) ?? open[0]).Activate(); // Esc works at once
        return () => End(null);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        BarNative.Cover(new WindowInteropHelper(this).Handle, _bounds);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Hint.VerticalAlignment = e.GetPosition(this).Y < ActualHeight / 2 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left) { _at = BarNative.Cursor(); }
        _right |= e.ChangedButton == System.Windows.Input.MouseButton.Right;
        CaptureMouse(); // the release belongs to this window as well: it must not reach the program below
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_right && e.ChangedButton == System.Windows.Input.MouseButton.Right) { _done(null); }
        else if (_at is not null && e.ChangedButton == System.Windows.Input.MouseButton.Left) { _done(_at); }
    }

    /// <summary>Enter takes the place under the pointer, for people who move it without a mouse.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.IsRepeat || e.Key is not (Key.Escape or Key.Enter)) { return; } // the Enter that opened this window may still be held
        e.Handled = true;
        _done(e.Key == Key.Enter ? BarNative.Cursor() : null);
    }
}
