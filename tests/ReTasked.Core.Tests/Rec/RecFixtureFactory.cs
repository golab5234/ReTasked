using System.Buffers.Binary;

namespace ReTasked.Core.Tests.Rec;

/// <summary>Builds synthetic .rec files with the STRUCTURE of the three local samples (record counts, message mix,
/// a ~15.6 ms tick, a constant hwnd and the stop key's orphan KEYDOWN at the end). No sample bytes are copied.</summary>
internal static class RecFixtureFactory
{
    public const uint KeyDown = 0x100, KeyUp = 0x101, Move = 0x200, LDown = 0x201, LUp = 0x202, RDown = 0x204, RUp = 0x205;
    private const uint Hwnd = 0x000A0B0C;
    private const int StopVk = 0x77; // F8, the owner's stop key
    private const int StopScan = 0x42;

    public readonly record struct RecRecord(uint Msg, uint ParamL, uint ParamH, uint Time);

    /// <summary>27 records: 13 key presses (down + up) and the orphan stop KEYDOWN.</summary>
    public static List<RecRecord> Keyboard(uint startTick = 0x0123_4567)
    {
        var clock = new Clock(startTick);
        var r = new List<RecRecord>();
        for (var i = 0; i < 13; i++)
        {
            int vk = 'A' + i, sc = 0x10 + i;
            r.Add(Key(KeyDown, vk, sc, clock.Next()));
            r.Add(Key(KeyUp, vk, sc, clock.Next()));
        }

        r.Add(Key(KeyDown, StopVk, StopScan, clock.Next()));
        return r;
    }

    /// <summary>143 records: moves with a left and a right click every 30 moves, and the orphan stop KEYDOWN.</summary>
    public static List<RecRecord> Click(uint startTick = 0x0200_0000)
    {
        var clock = new Clock(startTick);
        var r = new List<RecRecord>();
        var i = 0;
        while (r.Count < 142)
        {
            var (x, y) = (300 + (i * 7 % 1900), 200 + (i * 5 % 1100));
            if (i % 30 == 29 && r.Count + 4 <= 142)
            {
                r.Add(new RecRecord(LDown, (uint)x, (uint)y, clock.Next()));
                r.Add(new RecRecord(LUp, (uint)x, (uint)y, clock.Next()));
                r.Add(new RecRecord(RDown, (uint)x, (uint)y, clock.Next()));
                r.Add(new RecRecord(RUp, (uint)x, (uint)y, clock.Next()));
            }
            else
            {
                r.Add(new RecRecord(Move, (uint)x, (uint)y, clock.Next()));
            }

            i++;
        }

        r.Add(Key(KeyDown, StopVk, StopScan, clock.Next()));
        return r;
    }

    /// <summary>443 records: 442 moves sweeping the full logical range 0-2559 x 0-1439, and the orphan stop KEYDOWN.</summary>
    public static List<RecRecord> Movement(uint startTick = 0x0300_0000)
    {
        var clock = new Clock(startTick);
        var r = new List<RecRecord>();
        for (var i = 0; i < 442; i++)
        {
            r.Add(new RecRecord(Move, (uint)(i * 2559 / 441), (uint)(1439 - (i * 1439 / 441)), clock.Next()));
        }

        r.Add(Key(KeyDown, StopVk, StopScan, clock.Next()));
        return r;
    }

    public static byte[] ToBytes(IEnumerable<RecRecord> records, uint hwnd = Hwnd)
    {
        var list = records.ToList();
        var b = new byte[list.Count * 20];
        for (var i = 0; i < list.Count; i++)
        {
            var s = b.AsSpan(i * 20);
            BinaryPrimitives.WriteUInt32LittleEndian(s, list[i].Msg);
            BinaryPrimitives.WriteUInt32LittleEndian(s[4..], list[i].ParamL);
            BinaryPrimitives.WriteUInt32LittleEndian(s[8..], list[i].ParamH);
            BinaryPrimitives.WriteUInt32LittleEndian(s[12..], list[i].Time);
            BinaryPrimitives.WriteUInt32LittleEndian(s[16..], hwnd);
        }

        return b;
    }

    public static List<RecRecord> FromBytes(byte[] b)
    {
        var r = new List<RecRecord>();
        for (var i = 0; i + 20 <= b.Length; i += 20)
        {
            var s = b.AsSpan(i);
            r.Add(new RecRecord(BinaryPrimitives.ReadUInt32LittleEndian(s), BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
                BinaryPrimitives.ReadUInt32LittleEndian(s[8..]), BinaryPrimitives.ReadUInt32LittleEndian(s[12..])));
        }

        return r;
    }

    private static RecRecord Key(uint msg, int vk, int sc, uint time) => new(msg, (uint)(vk | (sc << 8)), (uint)sc, time);

    /// <summary>A 64 Hz tick: alternating 15 and 16 ms, wrapping like GetTickCount.</summary>
    private sealed class Clock(uint start)
    {
        private uint _t = start;
        private int _n;

        public uint Next()
        {
            var now = _t;
            _t = unchecked(_t + (uint)(_n++ % 2 == 0 ? 16 : 15));
            return now;
        }
    }
}
