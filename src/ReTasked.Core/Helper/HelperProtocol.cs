using System.Buffers.Binary;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;

namespace ReTasked.Core.Helper;

/// <summary>The closed command set between the program (pipe server) and the elevated input helper (pipe client).</summary>
public enum HelperCommand : byte
{
    /// <summary>First frame from the helper: the one-time secret.</summary>
    Hello = 1,
    Ping = 2,

    /// <summary>Up to <see cref="HelperProtocol.MaxBatch"/> input events.</summary>
    Send = 3,
    ReleaseAll = 4,

    /// <summary>Release everything and exit.</summary>
    Stop = 5,

    /// <summary>A new emergency stop key (i32 LE, 0 = none) after the user changed it.</summary>
    SetStopKey = 6,
}

[Flags]
public enum HelperStatus : byte
{
    None = 0,
    Ok = 1,

    /// <summary>The helper saw the emergency stop key since the last reply (it already released everything it held).</summary>
    StopKeyPressed = 2,
}

/// <summary>Frames: request = [command u8][length i32 LE][payload]; reply = [status u8][value i32 LE]. Strict length checks on both
/// sides: anything malformed ends the connection.</summary>
public static class HelperProtocol
{
    public const int SecretLength = 32;
    public const int MaxBatch = 16;
    public const int EventSize = 20;
    public const int HeaderSize = 5;
    public const int ReplySize = 5;

    public static byte[] Request(HelperCommand command, ReadOnlySpan<byte> payload = default)
    {
        var frame = new byte[HeaderSize + payload.Length];
        frame[0] = (byte)command;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1), payload.Length);
        payload.CopyTo(frame.AsSpan(HeaderSize));
        return frame;
    }

    /// <summary>Validates a request header; returns the payload length or -1 when the frame is not allowed.</summary>
    public static int PayloadLength(ReadOnlySpan<byte> header)
    {
        if (header.Length != HeaderSize)
        {
            return -1;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header[1..]);
        return (HelperCommand)header[0] switch
        {
            HelperCommand.Hello => length == SecretLength ? length : -1,
            HelperCommand.Ping or HelperCommand.ReleaseAll or HelperCommand.Stop => length == 0 ? 0 : -1,
            HelperCommand.SetStopKey => length == 4 ? length : -1,
            HelperCommand.Send => length > 0 && length <= MaxBatch * EventSize && length % EventSize == 0 ? length : -1,
            _ => -1,
        };
    }

    public static byte[] EncodeEvents(ReadOnlySpan<InputEvent> events)
    {
        if (events.Length is 0 or > MaxBatch)
        {
            throw new ArgumentOutOfRangeException(nameof(events), "1 to " + MaxBatch + " events per frame");
        }

        var bytes = new byte[events.Length * EventSize];
        for (var i = 0; i < events.Length; i++)
        {
            var e = events[i];
            var s = bytes.AsSpan(i * EventSize, EventSize);
            s[0] = (byte)e.Kind;
            s[1] = (byte)((e.Extended ? 1 : 0) | (e.Down ? 2 : 0) | (e.Horizontal ? 4 : 0));
            s[2] = (byte)e.Button;
            BinaryPrimitives.WriteUInt16LittleEndian(s[4..], (ushort)e.Vk);
            BinaryPrimitives.WriteUInt16LittleEndian(s[6..], (ushort)e.Scan);
            BinaryPrimitives.WriteInt32LittleEndian(s[8..], e.X);
            BinaryPrimitives.WriteInt32LittleEndian(s[12..], e.Y);
        }

        return bytes;
    }

    /// <summary>Decodes a Send payload; null when any field is out of range.</summary>
    public static InputEvent[]? DecodeEvents(ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0 || payload.Length % EventSize != 0 || payload.Length > MaxBatch * EventSize)
        {
            return null;
        }

        var events = new InputEvent[payload.Length / EventSize];
        for (var i = 0; i < events.Length; i++)
        {
            var s = payload.Slice(i * EventSize, EventSize);
            if (s[0] > (byte)InputKind.Unicode || (s[1] & ~7) != 0 || s[2] > (byte)MouseButton.X2 || s[3] != 0 || BinaryPrimitives.ReadInt32LittleEndian(s[16..]) != 0)
            {
                return null;
            }

            var vk = BinaryPrimitives.ReadUInt16LittleEndian(s[4..]);
            if (vk > 0xFF || (s[0] == (byte)InputKind.Unicode && (vk != 0 || (s[1] & ~2) != 0)))
            {
                return null;
            }

            events[i] = new InputEvent(
                (InputKind)s[0],
                vk,
                BinaryPrimitives.ReadUInt16LittleEndian(s[6..]),
                (s[1] & 1) != 0,
                (s[1] & 2) != 0,
                BinaryPrimitives.ReadInt32LittleEndian(s[8..]),
                BinaryPrimitives.ReadInt32LittleEndian(s[12..]),
                (MouseButton)s[2],
                (s[1] & 4) != 0);
        }

        return events;
    }

    public static byte[] EncodeStopKey(int vk)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, vk);
        return bytes;
    }

    /// <summary>The stop key of a SetStopKey payload; -1 when it is not a key code (0 = none).</summary>
    public static int DecodeStopKey(ReadOnlySpan<byte> payload) =>
        payload.Length == 4 && BinaryPrimitives.ReadInt32LittleEndian(payload) is var vk && vk is >= 0 and <= 0xFF ? vk : -1;

    public static byte[] Reply(HelperStatus status, int value)
    {
        var r = new byte[ReplySize];
        r[0] = (byte)status;
        BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(1), value);
        return r;
    }

    public static (HelperStatus Status, int Value) ReadReply(ReadOnlySpan<byte> reply) =>
        reply.Length == ReplySize ? ((HelperStatus)reply[0], BinaryPrimitives.ReadInt32LittleEndian(reply[1..])) : (HelperStatus.None, 0);

    /// <summary>Constant-time comparison of the secret.</summary>
    public static bool SecretMatches(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> received) =>
        expected.Length == SecretLength && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, received);
}
