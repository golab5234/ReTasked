using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Recording;

/// <summary>Turns recorded screen points into positions inside one window. The window is looked at when an event ARRIVES
/// (<see cref="Observe"/>), because events are stored later (the password check holds them back) and the window may have moved by then.
/// Its corner stands still while a button is held (see <see cref="WindowMapper"/>) and while the window is minimised or closed.</summary>
public sealed class WindowRecorder
{
    private readonly IWindowSource _source;
    private readonly nint _handle;
    private readonly HashSet<MouseButton> _held = [];
    private readonly Queue<(long Qpc, WindowView View, int Dpi)> _seen = new();
    private WindowRef _window;
    private PixelPoint _origin;
    private (WindowView View, int Dpi) _last;
    private (WindowView View, int Dpi) _now;

    private WindowRecorder(IWindowSource source, nint handle, WindowRef window, WindowView view)
    {
        _source = source;
        _handle = handle;
        _window = window;
        _origin = view.Origin;
        _last = _now = (view, window.Dpi);
    }

    /// <summary>Remembers where the window is at the time of an event; call it as soon as the event arrives, in time order.</summary>
    public void Observe(long qpc, MonitorLayout layout)
    {
        if (_source.View(_handle) is not { Minimised: false, Width: > 0, Height: > 0 } view)
        {
            return;
        }

        var seen = (view, WindowMapper.DpiAt(view, layout));
        if (seen != _last)
        {
            _last = seen;
            _seen.Enqueue((qpc, view, seen.Item2));
        }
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
        return window.Problem() is null ? new WindowRecorder(source, handle, window, view) : null;
    }

    public MouseTarget Target(long qpc, int x, int y, MouseButton? button, bool down)
    {
        while (_seen.TryPeek(out var next) && next.Qpc <= qpc)
        {
            _seen.Dequeue();
            _now = (next.View, next.Dpi);
        }

        if (button is { } pressed && down && _held.Contains(pressed))
        {
            _held.Clear(); // its release was never seen
        }

        if (_held.Count == 0)
        {
            var (view, dpi) = _now;
            _origin = view.Origin;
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
