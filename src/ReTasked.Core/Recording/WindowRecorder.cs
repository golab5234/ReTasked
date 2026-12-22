using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Recording;

/// <summary>Turns recorded screen points into positions inside one window. The corner of the window is read for every event, so the window may
/// move or change its size while recording; it stands still while a button is held (see <see cref="WindowMapper"/>) and while the window is
/// minimised or closed.</summary>
public sealed class WindowRecorder
{
    private readonly IWindowSource _source;
    private readonly nint _handle;
    private readonly HashSet<MouseButton> _held = [];
    private WindowRef _window;
    private PixelPoint _origin;

    private WindowRecorder(IWindowSource source, nint handle, WindowRef window, PixelPoint origin)
    {
        _source = source;
        _handle = handle;
        _window = window;
        _origin = origin;
    }

    /// <summary>Null when the window is gone, minimised or cannot be identified.</summary>
    public static WindowRecorder? Start(IWindowSource source, nint handle, MonitorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Identify(handle) is not { } id || source.View(handle) is not { Minimised: false } view)
        {
            return null;
        }

        var title = id.Title.Length > WindowRef.MaxTitle ? id.Title[..WindowRef.MaxTitle] : id.Title;
        var window = new WindowRef(title, id.ClassName, id.Process, view.Width, view.Height, WindowMapper.DpiAt(view, layout));
        return window.Problem() is null ? new WindowRecorder(source, handle, window, view.Origin) : null;
    }

    public MouseTarget Target(int x, int y, MouseButton? button, bool down, MonitorLayout layout)
    {
        if (button is { } pressed && down && _held.Contains(pressed))
        {
            _held.Clear(); // its release was never seen
        }

        if (_held.Count == 0 && _source.View(_handle) is { Minimised: false, Width: > 0, Height: > 0 } view)
        {
            _origin = view.Origin;
            var dpi = WindowMapper.DpiAt(view, layout);
            if (view.Width != _window.Width || view.Height != _window.Height || dpi != _window.Dpi)
            {
                _window = _window with { Width = view.Width, Height = view.Height, Dpi = dpi };
            }
        }

        if (button is { } b)
        {
            if (down)
            {
                _held.Add(b);
            }
            else
            {
                _held.Remove(b);
            }
        }

        return MouseTarget.ForWindow(new WindowPoint(_window, x - _origin.X, y - _origin.Y));
    }
}
