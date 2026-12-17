using System.Diagnostics;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>One Raw Input mouse report. Absolute = MOUSE_MOVE_ABSOLUTE (0-65535), else relative mickeys.</summary>
public readonly record struct RawMouseReport(long Qpc, int X, int Y, bool Absolute, bool VirtualDesktop, int ButtonFlags, short ButtonData, uint ExtraInfo, bool Sink);

/// <summary>Raw Input receiver: mouse and keyboard with RIDEV_INPUTSINK (background receive while a game has focus),
/// no RIDEV_NOLEGACY, read with GetRawInputData for the current WM_INPUT and then a GetRawInputBuffer loop. Game mode takes mouse deltas
/// from here; the hook guard takes the activity time from here.</summary>
public sealed unsafe class RawInputReceiver() : MessageWindowThread("ReTasked raw input")
{
    private const int HeaderSize = 24; // RAWINPUTHEADER on x64
    private const ushort MouseMoveAbsolute = 0x01;
    private const ushort MouseVirtualDesktop = 0x02;
    private readonly byte[] _buffer = new byte[1 << 16];
    private long _lastKeyboard;
    private long _lastMouse;
    private long _reports;

    public bool Registered { get; private set; }

    public int RegisterError { get; private set; }

    /// <summary>QPC of the last keyboard report.</summary>
    public long LastKeyboardQpc => Interlocked.Read(ref _lastKeyboard);

    /// <summary>QPC of the last mouse report.</summary>
    public long LastMouseQpc => Interlocked.Read(ref _lastMouse);

    public long Reports => Interlocked.Read(ref _reports);

    /// <summary>Called on the receiver thread for each mouse report.</summary>
    public Action<RawMouseReport>? MouseReport { get; set; }

    protected override void OnCreated()
    {
        var devices = stackalloc RawInputDevice[2];
        devices[0] = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = User32.RidevInputSink, Target = Hwnd };
        devices[1] = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = User32.RidevInputSink, Target = Hwnd };
        Registered = User32.RegisterRawInputDevices(devices, 2, (uint)sizeof(RawInputDevice));
        RegisterError = Registered ? 0 : System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != User32.WmInput)
        {
            return null;
        }

        Read(lParam);
        return null; // DefWindowProc must run for WM_INPUT so the system cleans up
    }

    private void Read(nint handle)
    {
        fixed (byte* buffer = _buffer)
        {
            var size = (uint)_buffer.Length;
            var r = User32.GetRawInputData(handle, User32.RidInput, buffer, ref size, HeaderSize);
            if (r != uint.MaxValue && r > 0)
            {
                Parse(buffer);
            }

            while (true)
            {
                var sz = (uint)_buffer.Length;
                var n = User32.GetRawInputBuffer(buffer, ref sz, HeaderSize);
                if (n == 0 || n == uint.MaxValue)
                {
                    break;
                }

                var p = buffer;
                for (uint i = 0; i < n; i++)
                {
                    Parse(p);
                    p += (*(uint*)(p + 4) + 7) & ~7u;
                }
            }
        }
    }

    private void Parse(byte* p)
    {
        var qpc = Stopwatch.GetTimestamp();
        Interlocked.Increment(ref _reports);
        var type = *(uint*)p;
        Interlocked.Exchange(ref type == 0 ? ref _lastMouse : ref _lastKeyboard, qpc);
        if (type != 0 || MouseReport is not { } handler)
        {
            return;
        }

        var sink = *(long*)(p + 16) == 1;
        var d = p + HeaderSize;
        var flags = *(ushort*)d;
        handler(new RawMouseReport(
            qpc,
            *(int*)(d + 12),
            *(int*)(d + 16),
            (flags & MouseMoveAbsolute) != 0,
            (flags & MouseVirtualDesktop) != 0,
            *(ushort*)(d + 4),
            *(short*)(d + 6),
            *(uint*)(d + 20),
            sink));
    }
}
