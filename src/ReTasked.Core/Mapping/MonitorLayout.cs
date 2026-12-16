using ReTasked.Core.Model;

namespace ReTasked.Core.Mapping;

/// <summary>The monitors as they are now, in physical pixels (the current display mode of each).</summary>
public sealed class MonitorLayout
{
    public MonitorLayout(IReadOnlyList<MonitorInfo> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (monitors.Count == 0)
        {
            throw new ArgumentException("A layout needs at least one monitor.", nameof(monitors));
        }

        Monitors = monitors;
        Primary = monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
        int left = monitors.Min(m => m.Bounds.X), top = monitors.Min(m => m.Bounds.Y);
        int right = monitors.Max(m => m.Bounds.Right), bottom = monitors.Max(m => m.Bounds.Bottom);
        VirtualDesktop = new PixelRect(left, top, right - left, bottom - top);
    }

    public IReadOnlyList<MonitorInfo> Monitors { get; }

    public MonitorInfo Primary { get; }

    /// <summary>Bounding rectangle of all monitors (SM_XVIRTUALSCREEN and friends).</summary>
    public PixelRect VirtualDesktop { get; }

    public MonitorInfo? Find(string id) => Monitors.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
}
