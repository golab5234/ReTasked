using ReTasked.Core.Model;

namespace ReTasked.Core.Mapping;

/// <summary>Where a pixel wait reads now: the point keeps its place on the monitor it was picked on. A monitor that is gone,
/// or that has another resolution or scale, gives a problem (a localisation key) instead of a guess.</summary>
public static class PixelMapper
{
    public const string MonitorMissing = "State.PixelMonitorMissing";
    public const string MonitorChanged = "State.PixelMonitorChanged";

    public static (PixelPoint? Point, string? ProblemKey) Resolve(PixelWaitAction wait, MonitorLayout current)
    {
        ArgumentNullException.ThrowIfNull(wait);
        ArgumentNullException.ThrowIfNull(current);
        var saved = wait.Monitor;
        var monitor = current.Monitors.FirstOrDefault(m => m.Bounds == saved.Bounds && m.Dpi == saved.Dpi) ?? current.Find(saved.Id);
        if (monitor is null)
        {
            return (null, MonitorMissing);
        }

        if (monitor.Bounds.Width != saved.Bounds.Width || monitor.Bounds.Height != saved.Bounds.Height || monitor.Dpi != saved.Dpi)
        {
            return (null, MonitorChanged);
        }

        return (new PixelPoint(monitor.Bounds.X + (wait.X - saved.Bounds.X), monitor.Bounds.Y + (wait.Y - saved.Bounds.Y)), null);
    }
}
