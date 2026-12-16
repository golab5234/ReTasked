using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ReTasked.Core.Format;
using ReTasked.Core.Model;

namespace ReTasked.Core.Tests.Format;

/// <summary>Builders for macros and for hand-made (also hostile) ZIP files.</summary>
internal static class FormatTestData
{
    public static readonly MonitorInfo Primary = new(@"\\.\DISPLAY1", new PixelRect(0, 0, 2560, 1440), 96, true);
    public static readonly MonitorInfo Left = new(@"\\.\DISPLAY2", new PixelRect(-3840, -200, 3840, 2160), 144, false);

    public static Macro SampleMacro()
    {
        var m = new Macro { Name = "sample" };
        m.Actions.Add(new KeyAction(0, 0x41, 0x1E, false, true));
        m.Actions.Add(new KeyAction(15_625, 0x41, 0x1E, false, false));
        m.Actions.Add(new MouseMoveAction(20_000, MouseTarget.FromScreen(100, 200, Primary)));
        m.Actions.Add(new MouseButtonAction(30_000, MouseButton.Left, true, MouseTarget.FromScreen(-10, 5, Left)));
        m.Actions.Add(new MouseButtonAction(31_000, MouseButton.Left, false, new MouseTarget(-10, 5, Left, 0.5, 0.25, CoordSpace.Client, 0.125, 0.75)));
        m.Actions.Add(new WheelAction(40_000, -120, false));
        m.Actions.Add(new WheelAction(41_000, 240, true));
        return m;
    }

    public static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public static byte[] Png(int width, int height)
    {
        var b = new byte[8 + 25 + 12];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), 13);
        Encoding.ASCII.GetBytes("IHDR").CopyTo(b, 12);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(20), (uint)height);
        b[24] = 8;
        b[25] = 6;
        Encoding.ASCII.GetBytes("IEND").CopyTo(b, 37);
        return b;
    }

    public static byte[] Write(Macro m)
    {
        using var ms = new MemoryStream();
        MacroWriter.Write(m, ms);
        return ms.ToArray();
    }

    public static Macro Read(byte[] file, MacroLimits? limits = null)
    {
        using var ms = new MemoryStream(file);
        return MacroReader.Read(ms, limits);
    }

    public static string ReadEntryText(byte[] zip, string name)
    {
        using var za = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        using var r = new StreamReader(za.GetEntry(name)!.Open(), Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>Builds a ZIP with exactly these entries in this order (duplicates and odd names allowed).</summary>
    public static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var za = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                using var s = za.CreateEntry(name, CompressionLevel.Optimal).Open();
                s.Write(data);
            }
        }

        return ms.ToArray();
    }

    public static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    public static string MacroJson(string extraHeader = "", string actions = "", string streams = "[]", string images = "[]") =>
        "{\"format\":\"retasked-macro\",\"formatVersion\":1,\"minReaderVersion\":1,\"name\":\"x\",\"capabilities\":[],\"monitors\":[],"
        + "\"streams\":" + streams + ",\"images\":" + images + extraHeader + ",\"actions\":[" + actions + "]}";

    /// <summary>Overwrites the declared uncompressed size of an entry in its local header and in the central directory.</summary>
    public static byte[] PatchDeclaredSize(byte[] zip, string name, uint size)
    {
        var copy = (byte[])zip.Clone();
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var hits = 0;
        for (var i = 0; i + 46 < copy.Length; i++)
        {
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(i));
            if (sig == 0x04034b50 && copy.AsSpan(i + 30, Math.Min(nameBytes.Length, copy.Length - i - 30)).SequenceEqual(nameBytes)
                && BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(i + 26)) == nameBytes.Length)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(i + 22), size);
                hits++;
            }
            else if (sig == 0x02014b50 && copy.AsSpan(i + 46, Math.Min(nameBytes.Length, copy.Length - i - 46)).SequenceEqual(nameBytes)
                && BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(i + 28)) == nameBytes.Length)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(i + 24), size);
                hits++;
            }
        }

        if (hits != 2)
        {
            throw new InvalidOperationException("entry headers not found: " + hits);
        }

        return copy;
    }
}
