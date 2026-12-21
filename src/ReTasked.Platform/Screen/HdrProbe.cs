using System.Runtime.InteropServices;

namespace ReTasked.Platform.Screen;

/// <summary>Whether HDR (Advanced Color) is on for a monitor, by its GDI device name (\\.\DISPLAYn): QueryDisplayConfig, then
/// DisplayConfigGetDeviceInfo with the source name and the advanced colour info of each active path. Null = unknown.</summary>
public static unsafe partial class HdrProbe
{
    private const uint QdcOnlyActivePaths = 2;
    private const int GetSourceName = 1;
    private const int GetAdvancedColorInfo = 9;
    private const int PathSize = 72;
    private const int ModeSize = 64;

    public static bool? IsOn(string gdiDeviceName)
    {
        try
        {
            if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount) != 0 || pathCount == 0)
            {
                return null;
            }

            var paths = new byte[pathCount * PathSize];
            var modes = new byte[modeCount * ModeSize];
            fixed (byte* p = paths)
            fixed (byte* m = modes)
            {
                if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, p, ref modeCount, m, 0) != 0)
                {
                    return null;
                }

                for (var i = 0; i < pathCount; i++)
                {
                    var path = p + (i * PathSize);
                    // sourceInfo: adapterId (8), id (4) at offset 0; targetInfo: adapterId (8), id (4) at offset 20.
                    var source = new SourceName { Type = GetSourceName, Size = (uint)sizeof(SourceName), AdapterLow = *(uint*)path, AdapterHigh = *(int*)(path + 4), Id = *(uint*)(path + 8) };
                    if (DisplayConfigGetDeviceInfo(&source) != 0 || !string.Equals(new string(source.Name), gdiDeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var color = new AdvancedColor { Type = GetAdvancedColorInfo, Size = (uint)sizeof(AdvancedColor), AdapterLow = *(uint*)(path + 20), AdapterHigh = *(int*)(path + 24), Id = *(uint*)(path + 28) };
                    return DisplayConfigGetDeviceInfo(&color) == 0 ? (color.Value & 2) != 0 : null;
                }
            }

            return null;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public int Type;
        public uint Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
        public fixed char Name[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColor
    {
        public int Type;
        public uint Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
        public uint Value;
        public int ColorEncoding;
        public uint BitsPerColorChannel;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, byte* pathArray, ref uint numModeInfoArrayElements, byte* modeInfoArray, nint currentTopologyId);

    [LibraryImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static partial int DisplayConfigGetDeviceInfo(SourceName* packet);

    [LibraryImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static partial int DisplayConfigGetDeviceInfo(AdvancedColor* packet);
}
