using System.Buffers.Binary;
using ReTasked.Core.Format;
using ReTasked.Core.Model;

namespace ReTasked.Core.Rec;

/// <summary>Screen at recording time. TinyTask is not DPI-aware, so .rec coordinates are LOGICAL pixels of the primary monitor.</summary>
/// <param name="LogicalWidth">Logical width of the recording screen (physical width / scale).</param>
/// <param name="LogicalHeight">Logical height of the recording screen.</param>
/// <param name="ScalePercent">Windows scaling at recording time, 100-500.</param>
/// <param name="MonitorId">Monitor id stored in the imported macro; the mapper falls back to the primary monitor when it is not present.</param>
/// <param name="PhysicalWidth">Physical width of the recording screen when known (the logical size does not round-trip at every scale); 0 = from the logical size.</param>
/// <param name="PhysicalHeight">Physical height of the recording screen when known; 0 = from the logical size.</param>
public sealed record RecImportOptions(int LogicalWidth, int LogicalHeight, int ScalePercent = 100, string MonitorId = "rec-import", int PhysicalWidth = 0, int PhysicalHeight = 0);

public sealed record RecImportResult(Macro Macro, int RecordCount, bool OrphanKeyDownRemoved);

/// <summary>Imports TinyTask .rec files: no header, 20-byte little-endian EVENTMSG records
/// (message, paramL, paramH, time in GetTickCount ms, hwnd), parsed by fixed offsets, never by marshalling.</summary>
public static class RecImporter
{
    public const int RecordSize = 20;
    public const long MaxBytes = 64L * 1024 * 1024;

    private const uint WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;
    private const uint WmMouseMove = 0x200, WmLButtonDown = 0x201, WmLButtonUp = 0x202, WmRButtonDown = 0x204, WmRButtonUp = 0x205;
    private const uint WmMButtonDown = 0x207, WmMButtonUp = 0x208;

    public static RecImportResult Import(ReadOnlySpan<byte> data, RecImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ScalePercent, 100, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.ScalePercent, 500, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.LogicalWidth, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.LogicalHeight, 1, nameof(options));

        if (data.Length > MaxBytes)
        {
            throw new MacroFormatException($"The .rec file is too large (the limit is {MaxBytes / (1024 * 1024)} MB).");
        }

        if (data.Length == 0 || data.Length % RecordSize != 0)
        {
            throw new MacroFormatException("This is not a TinyTask .rec file: its length is not a multiple of 20 bytes.");
        }

        var scale = options.ScalePercent;
        var monitor = new MonitorInfo(
            options.MonitorId,
            new PixelRect(
                0,
                0,
                options.PhysicalWidth > 0 ? options.PhysicalWidth : RecCoordinates.ToPhysical(options.LogicalWidth - 1, scale) + 1,
                options.PhysicalHeight > 0 ? options.PhysicalHeight : RecCoordinates.ToPhysical(options.LogicalHeight - 1, scale) + 1),
            96 * scale / 100,
            true);

        var count = data.Length / RecordSize;
        var macro = new Macro();
        uint previous = 0;
        long elapsedMs = 0;
        for (var i = 0; i < count; i++)
        {
            var r = data.Slice(i * RecordSize, RecordSize);
            var msg = BinaryPrimitives.ReadUInt32LittleEndian(r);
            var pL = BinaryPrimitives.ReadUInt32LittleEndian(r[4..]);
            var pH = BinaryPrimitives.ReadUInt32LittleEndian(r[8..]);
            var time = BinaryPrimitives.ReadUInt32LittleEndian(r[12..]);
            if (i == 0)
            {
                previous = time;
            }

            // DWORD tick: the unsigned difference survives the 49.7-day wrap; a step back (a clock change) is a huge difference and counts as 0.
            var step = unchecked(time - previous);
            elapsedMs += step > int.MaxValue ? 0 : step;
            previous = time;
            macro.Actions.Add(ToAction(i, msg, pL, pH, elapsedMs * 1000, monitor, scale));
        }

        var orphan = macro.Actions[^1] is KeyAction { Down: true };
        if (orphan)
        {
            macro.Actions.RemoveAt(macro.Actions.Count - 1); // the stop key's KEYDOWN, never released in the file
        }

        return new RecImportResult(macro, count, orphan);
    }

    /// <summary>Logical (TinyTask) size of a screen with the given physical size and scaling.</summary>
    public static int LogicalSize(int physical, int scalePercent) => RecCoordinates.ToLogical(physical, scalePercent);

    /// <summary>Windows scaling steps offered by the import dialog.</summary>
    public static IReadOnlyList<int> ScaleSteps { get; } = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500];

    /// <summary>The scaling to suggest for a recording screen of the given physical size: the current one when every mouse coordinate
    /// fits its logical screen, otherwise the largest step that fits (coordinates beyond the logical screen mean a smaller scale).</summary>
    public static int SuggestScale(ReadOnlySpan<byte> data, int physicalWidth, int physicalHeight, int currentScale)
    {
        int maxX = 0, maxY = 0;
        for (var i = 0; i + RecordSize <= data.Length; i += RecordSize)
        {
            var msg = BinaryPrimitives.ReadUInt32LittleEndian(data[i..]);
            if (msg is >= WmMouseMove and <= WmMButtonUp)
            {
                // Signed: a point on a monitor left of or above the primary is negative and says nothing about the scale.
                maxX = Math.Max(maxX, Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(data[(i + 4)..]), 0, short.MaxValue));
                maxY = Math.Max(maxY, Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(data[(i + 8)..]), 0, short.MaxValue));
            }
        }

        bool Fits(int s) => maxX < RecCoordinates.ToLogical(physicalWidth, s) && maxY < RecCoordinates.ToLogical(physicalHeight, s);
        if (ScaleSteps.Contains(currentScale) && Fits(currentScale))
        {
            return currentScale;
        }

        return ScaleSteps.Where(Fits).DefaultIfEmpty(100).Max();
    }

    private static MacroAction ToAction(int index, uint msg, uint pL, uint pH, long timeUs, MonitorInfo monitor, int scale)
    {
        switch (msg)
        {
            case WmKeyDown or WmKeyUp or WmSysKeyDown or WmSysKeyUp:
                var vk = (int)(pL & 0xFF);
                if (vk is 0 or 0xFF || pL > 0xFFFF || (pH & ~0x80FFu) != 0)
                {
                    throw Garbage(index);
                }

                var sc = (int)(pH & 0xFF);
                return new KeyAction(timeUs, vk, sc != 0 ? sc : (int)((pL >> 8) & 0xFF), (pH & 0x8000) != 0, msg is WmKeyDown or WmSysKeyDown);
            case WmMouseMove or WmLButtonDown or WmLButtonUp or WmRButtonDown or WmRButtonUp or WmMButtonDown or WmMButtonUp:
                var lx = (int)pL;
                var ly = (int)pH;
                if (lx is < short.MinValue or > short.MaxValue || ly is < short.MinValue or > short.MaxValue)
                {
                    throw Garbage(index);
                }

                var target = MouseTarget.FromScreen(RecCoordinates.ToPhysical(lx, scale), RecCoordinates.ToPhysical(ly, scale), monitor);
                return msg switch
                {
                    WmMouseMove => new MouseMoveAction(timeUs, target),
                    WmLButtonDown => new MouseButtonAction(timeUs, MouseButton.Left, true, target),
                    WmLButtonUp => new MouseButtonAction(timeUs, MouseButton.Left, false, target),
                    WmRButtonDown => new MouseButtonAction(timeUs, MouseButton.Right, true, target),
                    WmRButtonUp => new MouseButtonAction(timeUs, MouseButton.Right, false, target),
                    WmMButtonDown => new MouseButtonAction(timeUs, MouseButton.Middle, true, target),
                    _ => new MouseButtonAction(timeUs, MouseButton.Middle, false, target),
                };
            default:
                throw Garbage(index);
        }
    }

    private static MacroFormatException Garbage(int index) =>
        new($"This is not a valid TinyTask .rec file: record {index + 1} is not a keyboard or mouse event this format can contain.");
}

/// <summary>Logical (TinyTask) to physical pixels and back, by pixel centres, so a round trip returns the same value for 100-500%.</summary>
internal static class RecCoordinates
{
    public static int ToPhysical(int logical, int scalePercent) => (int)Math.Floor((logical + 0.5) * scalePercent / 100.0);

    public static int ToLogical(int physical, int scalePercent) => (int)Math.Floor((physical + 0.5) * 100.0 / scalePercent);
}
