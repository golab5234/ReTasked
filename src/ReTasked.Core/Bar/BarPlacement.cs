using System.Globalization;
using ReTasked.Core.Model;

namespace ReTasked.Core.Bar;

/// <summary>A screen edge the bar touches (and can hide behind).</summary>
public enum BarEdge
{
    None,
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>Targets of the "Move bar to..." menu, the keyboard alternative to dragging.</summary>
public enum BarSpot
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

/// <summary>Placement of the compact bar in physical pixels. Nothing assumes a bottom taskbar: the work area and the taskbar
/// rectangle come from the system, and the taskbar may sit on any side.</summary>
public static class BarPlacement
{
    /// <summary>The work area minus the taskbar band when the two overlap (an auto-hide taskbar leaves the work area equal to the monitor).</summary>
    public static PixelRect UsableArea(PixelRect work, PixelRect? taskbar)
    {
        if (taskbar is not { } t || !Intersects(work, t))
        {
            return work;
        }

        if (t.Width >= t.Height)
        {
            var atTop = t.Y + (t.Height / 2) < work.Y + (work.Height / 2);
            return atTop
                ? new PixelRect(work.X, t.Bottom, work.Width, work.Bottom - t.Bottom)
                : new PixelRect(work.X, work.Y, work.Width, t.Y - work.Y);
        }

        var atLeft = t.X + (t.Width / 2) < work.X + (work.Width / 2);
        return atLeft
            ? new PixelRect(t.Right, work.Y, work.Right - t.Right, work.Height)
            : new PixelRect(work.X, work.Y, t.X - work.X, work.Height);
    }

    /// <summary>Aligns the bar to every area edge closer than <paramref name="threshold"/> pixels and keeps it inside the area.</summary>
    public static PixelRect Snap(PixelRect bar, PixelRect area, int threshold)
    {
        var x = bar.X;
        var y = bar.Y;
        if (Math.Abs(x - area.X) <= threshold)
        {
            x = area.X;
        }
        else if (Math.Abs(area.Right - bar.Right) <= threshold)
        {
            x = area.Right - bar.Width;
        }

        if (Math.Abs(y - area.Y) <= threshold)
        {
            y = area.Y;
        }
        else if (Math.Abs(area.Bottom - bar.Bottom) <= threshold)
        {
            y = area.Bottom - bar.Height;
        }

        return Clamp(bar with { X = x, Y = y }, area);
    }

    /// <summary>Keeps the rectangle inside the area (the top-left corner wins when the bar is larger than the area).</summary>
    public static PixelRect Clamp(PixelRect bar, PixelRect area) => bar with
    {
        X = Math.Max(area.X, Math.Min(bar.X, area.Right - bar.Width)),
        Y = Math.Max(area.Y, Math.Min(bar.Y, area.Bottom - bar.Height)),
    };

    /// <summary>The edge the bar touches and can slide behind: an outer edge with no neighbouring monitor beyond it.</summary>
    public static BarEdge HideEdge(PixelRect bar, PixelRect area, IReadOnlyList<PixelRect> allAreas)
    {
        ArgumentNullException.ThrowIfNull(allAreas);
        var cx = bar.X + (bar.Width / 2);
        var cy = bar.Y + (bar.Height / 2);
        (BarEdge Edge, bool Touches, int Px, int Py)[] edges =
        [
            (BarEdge.Top, bar.Y <= area.Y, cx, area.Y - 1),
            (BarEdge.Bottom, bar.Bottom >= area.Bottom, cx, area.Bottom),
            (BarEdge.Left, bar.X <= area.X, area.X - 1, cy),
            (BarEdge.Right, bar.Right >= area.Right, area.Right, cy),
        ];
        foreach (var (edge, touches, px, py) in edges)
        {
            if (touches && !allAreas.Any(a => a.Contains(px, py)))
            {
                return edge;
            }
        }

        return BarEdge.None;
    }

    /// <summary>The edge the bar can hide behind on real screens: an edge of the work area that is also an edge of its monitor
    /// (a taskbar edge is not), with no monitor and no taskbar beyond it (the bar never slides over a taskbar or into a neighbouring screen).</summary>
    public static BarEdge HideEdge(PixelRect bar, PixelRect area, IReadOnlyList<PixelRect> workAreas, IReadOnlyList<PixelRect> monitors, PixelRect? taskbar)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        ArgumentNullException.ThrowIfNull(monitors);
        var cx = bar.X + (bar.Width / 2);
        var cy = bar.Y + (bar.Height / 2);
        var monitor = monitors.FirstOrDefault(m => m.Contains(cx, cy), area);
        (BarEdge Edge, bool Touches, bool ScreenEdge, int Px, int Py)[] edges =
        [
            (BarEdge.Top, bar.Y <= area.Y, area.Y == monitor.Y, cx, area.Y - 1),
            (BarEdge.Bottom, bar.Bottom >= area.Bottom, area.Bottom == monitor.Bottom, cx, area.Bottom),
            (BarEdge.Left, bar.X <= area.X, area.X == monitor.X, area.X - 1, cy),
            (BarEdge.Right, bar.Right >= area.Right, area.Right == monitor.Right, area.Right, cy),
        ];
        foreach (var (edge, touches, screenEdge, px, py) in edges)
        {
            if (touches && screenEdge && !monitors.Any(m => m.Contains(px, py)) && !workAreas.Any(a => a.Contains(px, py))
                && taskbar?.Contains(px, py) != true)
            {
                return edge;
            }
        }

        return BarEdge.None;
    }

    /// <summary>The bar slid behind the edge so that only <paramref name="peek"/> pixels stay visible.</summary>
    public static PixelRect Hidden(PixelRect bar, PixelRect area, BarEdge edge, int peek) => edge switch
    {
        BarEdge.Top => bar with { Y = area.Y - bar.Height + peek },
        BarEdge.Bottom => bar with { Y = area.Bottom - peek },
        BarEdge.Left => bar with { X = area.X - bar.Width + peek },
        BarEdge.Right => bar with { X = area.Right - peek },
        _ => bar,
    };

    public static PixelRect At(BarSpot spot, int width, int height, PixelRect area)
    {
        var x = spot switch
        {
            BarSpot.TopLeft or BarSpot.BottomLeft => area.X,
            BarSpot.TopRight or BarSpot.BottomRight => area.Right - width,
            _ => area.X + ((area.Width - width) / 2),
        };
        var y = spot is BarSpot.TopLeft or BarSpot.TopCenter or BarSpot.TopRight ? area.Y : area.Bottom - height;
        return new PixelRect(x, y, width, height);
    }

    /// <summary>Clamps the bar into the area it overlaps most; when it overlaps none (its monitor was unplugged), into the primary area.</summary>
    public static PixelRect EnsureVisible(PixelRect bar, IReadOnlyList<PixelRect> areas, PixelRect primaryArea)
    {
        ArgumentNullException.ThrowIfNull(areas);
        var best = primaryArea;
        long bestOverlap = 0;
        foreach (var a in areas)
        {
            var overlap = Overlap(bar, a);
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                best = a;
            }
        }

        return Clamp(bar, best);
    }

    /// <summary>A key for the monitor layout: positions are remembered per layout, independent of the enumeration order.</summary>
    public static string LayoutKey(IEnumerable<MonitorInfo> monitors) =>
        string.Join(
            "|",
            monitors.OrderBy(m => m.Id, StringComparer.Ordinal)
                .Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Id}:{m.Bounds.X},{m.Bounds.Y},{m.Bounds.Width},{m.Bounds.Height}@{m.Dpi}")));

    private static bool Intersects(PixelRect a, PixelRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static long Overlap(PixelRect a, PixelRect b)
    {
        long w = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        long h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}
