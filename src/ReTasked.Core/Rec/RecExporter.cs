using System.Buffers.Binary;
using ReTasked.Core.Model;

namespace ReTasked.Core.Rec;

/// <summary>Exports to TinyTask .rec. LOSSY: no wheel, no middle or X buttons, no unknown actions, no pixel waits, no typed text, no positions inside a window,
/// millisecond timing only; coordinates become logical pixels at the given scale.</summary>
public static class RecExporter
{
    /// <summary>What an export would lose, for the warning before it: the number of pixel waits, typed texts and window positions (TinyTask has none).</summary>
    public static int LostActions(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        return macro.Actions.Count(a => a is PixelWaitAction or TypeTextAction || Mapping.WindowMapper.TargetOf(a)?.InWindow is not null);
    }

    public static byte[] Export(Macro macro, int scalePercent = 100)
    {
        ArgumentNullException.ThrowIfNull(macro);
        ArgumentOutOfRangeException.ThrowIfLessThan(scalePercent, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scalePercent, 500);

        var records = new List<(uint Msg, uint L, uint H, uint Time)>();
        foreach (var a in macro.Actions)
        {
            var time = unchecked((uint)(a.TimeUs / 1000));
            if (Mapping.WindowMapper.TargetOf(a)?.InWindow is not null)
            {
                continue; // an offset is not a screen position
            }

            switch (a)
            {
                case KeyAction k:
                    records.Add((k.Down ? 0x100u : 0x101u, (uint)(k.Vk | (k.ScanCode << 8)), (uint)(k.ScanCode | (k.Extended ? 0x8000 : 0)), time));
                    break;
                case MouseMoveAction m:
                    records.Add((0x200u, Logical(m.Target.X, scalePercent), Logical(m.Target.Y, scalePercent), time));
                    break;
                case MouseButtonAction { Button: MouseButton.Left or MouseButton.Right } b:
                    var msg = (b.Button, b.Down) switch
                    {
                        (MouseButton.Left, true) => 0x201u,
                        (MouseButton.Left, false) => 0x202u,
                        (MouseButton.Right, true) => 0x204u,
                        _ => 0x205u,
                    };
                    records.Add((msg, Logical(b.Target.X, scalePercent), Logical(b.Target.Y, scalePercent), time));
                    break;
            }
        }

        var bytes = new byte[records.Count * RecImporter.RecordSize];
        for (var i = 0; i < records.Count; i++)
        {
            var s = bytes.AsSpan(i * RecImporter.RecordSize);
            BinaryPrimitives.WriteUInt32LittleEndian(s, records[i].Msg);
            BinaryPrimitives.WriteUInt32LittleEndian(s[4..], records[i].L);
            BinaryPrimitives.WriteUInt32LittleEndian(s[8..], records[i].H);
            BinaryPrimitives.WriteUInt32LittleEndian(s[12..], records[i].Time);
        }

        return bytes;
    }

    private static uint Logical(int physical, int scale) => unchecked((uint)RecCoordinates.ToLogical(physical, scale));
}
