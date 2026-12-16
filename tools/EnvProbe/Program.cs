using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace EnvProbe;

internal static class Program
{
    private const int WmInput = 0x00FF;
    private const int WmHotKey = 0x0312;
    private const ushort VkF13 = 0x7C;

    private static readonly Dictionary<string, object?> Result = [];
    private static readonly object Gate = new();
    private static string _out = "probe-out";

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args.Length > 0 ? args[0] : "probe-out";
        Directory.CreateDirectory(_out);

        // A probe that hangs must not hide the results already collected.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(4));
            Set("watchdog", "timed out");
            Save();
            Environment.Exit(2);
        })
        { IsBackground = true };
        watchdog.Start();

        var window = new Window
        {
            Title = "EnvProbe",
            Width = 640,
            Height = 400,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.DarkSlateBlue,
            Content = new System.Windows.Controls.TextBlock { Text = "EnvProbe", FontSize = 48, Foreground = Brushes.White },
        };
        window.Show();
        Pump(1500);
        var handle = new WindowInteropHelper(window).Handle;

        Probe("session", () => Session(handle));
        Probe("display", Display);
        Probe("wpfRender", () => WpfRender(window));
        Probe("dwmBackdrop", () => Backdrop(handle));
        Probe("llHooks", () => Hooks(handle));
        Probe("rawInput", () => RawInput(handle));
        Probe("registerHotKey", () => HotKeys(handle));
        Probe("gdiBitBlt", BitBlt);
        Probe("dxgi", Dxgi);
        Probe("windowsGraphicsCapture", () => Capture(handle));
        Probe("timer30s", Timer);

        window.Close();
        Save();
        return 0;
    }

    private static void Probe(string name, Func<object> probe)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            Set(name, probe());
        }
        catch (Exception e)
        {
            Set(name, new { failed = e.GetType().Name + ": " + e.Message });
        }

        Console.WriteLine($"{name}: {clock.ElapsedMilliseconds} ms");
        Save();
    }

    private static void Set(string name, object value)
    {
        lock (Gate)
        {
            Result[name] = value;
        }
    }

    private static void Save()
    {
        lock (Gate)
        {
            var json = JsonSerializer.Serialize(Result, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(_out, "probe.json"), json);
        }
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static object Session(nint handle)
    {
        var desktop = Native.OpenInputDesktop(0, false, 0x0001);
        var desktopError = desktop == 0 ? Marshal.GetLastWin32Error() : 0;
        if (desktop != 0)
        {
            Native.CloseDesktop(desktop);
        }

        Native.SetForegroundWindow(handle);
        Pump(300);
        using var identity = WindowsIdentity.GetCurrent();
        return new
        {
            os = RuntimeInformation.OSDescription,
            osArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            sessionId = Process.GetCurrentProcess().SessionId,
            userInteractive = Environment.UserInteractive,
            remoteSession = Native.GetSystemMetrics(0x1000) != 0,
            inputDesktopOpens = desktop != 0,
            inputDesktopError = desktopError,
            ownWindowIsForeground = Native.GetForegroundWindow() == handle,
            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
        };
    }

    private static object Display() => new
    {
        width = Native.GetSystemMetrics(0),
        height = Native.GetSystemMetrics(1),
        monitors = Native.GetSystemMetrics(80),
        virtualWidth = Native.GetSystemMetrics(78),
        virtualHeight = Native.GetSystemMetrics(79),
        dpi = Native.GetDpiForSystem(),
        wpfRenderTier = RenderCapability.Tier >> 16,
    };

    private static object WpfRender(Window window)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        SavePng(bitmap, "wpf-render.png");
        return new { ok = true, distinctColors = DistinctColors(bitmap) };
    }

    private static object Backdrop(nint handle)
    {
        var composition = Native.DwmIsCompositionEnabled(out var enabled);
        var mica = 2;
        var hr = Native.DwmSetWindowAttribute(handle, 38, ref mica, sizeof(int));
        Pump(500);
        return new { compositionCall = composition, compositionEnabled = enabled, systemBackdropHResult = hr };
    }

    private static Input Key(ushort vk, bool up) => new()
    {
        Type = 1,
        Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Flags = up ? 2u : 0u } },
    };

    private static Input Move(int dx, int dy) => new()
    {
        Type = 0,
        Data = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = 0x0001 } },
    };

    private static uint Send(params Input[] inputs) => Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    private static object Hooks(nint handle)
    {
        int keys = 0, injectedKeys = 0, moves = 0, injectedMoves = 0;
        HookProc keyboard = (code, w, l) =>
        {
            if (code >= 0 && Marshal.ReadInt32(l) == VkF13)
            {
                keys++;
                if ((Marshal.ReadInt32(l, 8) & 0x10) != 0)
                {
                    injectedKeys++;
                }
            }

            return Native.CallNextHookEx(0, code, w, l);
        };
        HookProc mouse = (code, w, l) =>
        {
            if (code >= 0 && w == 0x0200)
            {
                moves++;
                if ((Marshal.ReadInt32(l, 12) & 0x01) != 0)
                {
                    injectedMoves++;
                }
            }

            return Native.CallNextHookEx(0, code, w, l);
        };

        var keyboardHook = Native.SetWindowsHookExW(13, keyboard, 0, 0);
        var mouseHook = Native.SetWindowsHookExW(14, mouse, 0, 0);
        try
        {
            var sent = Send(Key(VkF13, false), Key(VkF13, true), Move(10, 10), Move(-10, -10));
            var sendError = Marshal.GetLastWin32Error();
            Pump(1000);
            return new { keyboardHook = keyboardHook != 0, mouseHook = mouseHook != 0, sent, sendError, keys, injectedKeys, moves, injectedMoves };
        }
        finally
        {
            Native.UnhookWindowsHookEx(keyboardHook);
            Native.UnhookWindowsHookEx(mouseHook);
            GC.KeepAlive(keyboard);
            GC.KeepAlive(mouse);
        }
    }

    private static object RawInput(nint handle)
    {
        var messages = 0;
        var source = HwndSource.FromHwnd(handle);
        HwndSourceHook hook = (nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg == WmInput)
            {
                messages++;
            }

            return 0;
        };
        source.AddHook(hook);
        RawInputDevice[] devices =
        [
            new() { UsagePage = 1, Usage = 2, Flags = 0x100, Target = handle },
            new() { UsagePage = 1, Usage = 6, Flags = 0x100, Target = handle },
        ];
        var registered = Native.RegisterRawInputDevices(devices, 2, (uint)Marshal.SizeOf<RawInputDevice>());
        Send(Key(VkF13, false), Key(VkF13, true), Move(10, 10), Move(-10, -10));
        Pump(1000);
        source.RemoveHook(hook);
        return new { registered, wmInputMessages = messages };
    }

    private static object HotKeys(nint handle)
    {
        var received = new HashSet<int>();
        var source = HwndSource.FromHwnd(handle);
        HwndSourceHook hook = (nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg == WmHotKey)
            {
                received.Add((int)w);
            }

            return 0;
        };
        source.AddHook(hook);
        var report = new Dictionary<string, object>();
        (string Name, ushort Vk)[] keys = [("F9", 0x78), ("F10", 0x79), ("F12", 0x7B), ("F13", VkF13)];
        for (var i = 0; i < keys.Length; i++)
        {
            var id = i + 1;
            var registered = Native.RegisterHotKey(handle, id, 0x4000, keys[i].Vk);
            var error = registered ? 0 : Marshal.GetLastWin32Error();
            if (registered)
            {
                Send(Key(keys[i].Vk, false), Key(keys[i].Vk, true));
                Pump(500);
                Native.UnregisterHotKey(handle, id);
            }

            report[keys[i].Name] = new { registered, error, firedByInjectedKey = received.Contains(id) };
        }

        source.RemoveHook(hook);
        return report;
    }

    private static object BitBlt()
    {
        int width = Native.GetSystemMetrics(0), height = Native.GetSystemMetrics(1);
        var screen = Native.GetDC(0);
        var memory = Native.CreateCompatibleDC(screen);
        var handle = Native.CreateCompatibleBitmap(screen, width, height);
        var previous = Native.SelectObject(memory, handle);
        try
        {
            var ok = Native.BitBlt(memory, 0, 0, width, height, screen, 0, 0, 0x00CC0020 | 0x40000000);
            var error = ok ? 0 : Marshal.GetLastWin32Error();
            Native.SelectObject(memory, previous);
            var bitmap = Imaging.CreateBitmapSourceFromHBitmap(handle, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            SavePng(bitmap, "gdi-bitblt.png");
            return new { ok, error, width, height, distinctColors = DistinctColors(bitmap) };
        }
        finally
        {
            Native.DeleteObject(handle);
            Native.DeleteDC(memory);
            _ = Native.ReleaseDC(0, screen);
        }
    }

    // COM methods are called by vtable slot: the spike needs no interop package.
    private static unsafe nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    private static unsafe object Dxgi()
    {
        var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Marshal.ThrowExceptionForHR(Native.CreateDXGIFactory1(in factoryId, out var factory));
        var adapters = new List<object>();
        var description = stackalloc byte[320];
        for (uint a = 0; ; a++)
        {
            nint adapter;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(factory, 12))(factory, a, &adapter) < 0)
            {
                break;
            }

            _ =((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(adapter, 10))(adapter, description);
            var name = new string((char*)description);
            var outputs = new List<object>();
            for (uint o = 0; ; o++)
            {
                nint output;
                if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(adapter, 7))(adapter, o, &output) < 0)
                {
                    break;
                }

                outputs.Add(new { desktopDuplicationHResult = Duplicate(adapter, output) });
                Marshal.Release(output);
            }

            adapters.Add(new { name, outputs });
            Marshal.Release(adapter);
        }

        Marshal.Release(factory);
        return new { adapters };
    }

    private static unsafe int Duplicate(nint adapter, nint output)
    {
        // A device on a specific adapter requires driver type UNKNOWN (0).
        var hr = Native.D3D11CreateDevice(adapter, 0, 0, 0x20, 0, 0, 7, out var device, out _, out var context);
        if (hr < 0)
        {
            return hr;
        }

        var outputId = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        hr = Marshal.QueryInterface(output, in outputId, out var output1);
        if (hr >= 0)
        {
            nint duplication;
            hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(output1, 22))(output1, device, &duplication);
            if (hr >= 0)
            {
                Marshal.Release(duplication);
            }

            Marshal.Release(output1);
        }

        Marshal.Release(context);
        Marshal.Release(device);
        return hr;
    }

    private static unsafe object Capture(nint window)
    {
        if (!GraphicsCaptureSession.IsSupported())
        {
            return new { isSupported = false };
        }

        // Driver type HARDWARE (1) first, WARP (5) as the fallback of a machine without a GPU.
        var driver = "hardware";
        var hr = Native.D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out var device, out _, out var context);
        if (hr < 0)
        {
            driver = "warp";
            Marshal.ThrowExceptionForHR(Native.D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out device, out _, out context));
        }

        var dxgiDeviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in dxgiDeviceId, out var dxgiDevice));
        Marshal.ThrowExceptionForHR(Native.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var graphics));
        var winrtDevice = WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(graphics);

        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(Native.WindowsCreateString(className, className.Length, out var hstring));
        var interopId = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        Marshal.ThrowExceptionForHR(Native.RoGetActivationFactory(hstring, in interopId, out var interop));
        _ = Native.WindowsDeleteString(hstring);
        var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint itemPointer;
        var monitor = Native.MonitorFromWindow(window, 1);
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(interop, 4))(interop, monitor, &itemId, &itemPointer));
        var item = GraphicsCaptureItem.FromAbi(itemPointer);

        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.StartCapture();
        var clock = Stopwatch.StartNew();
        Direct3D11CaptureFrame? frame = null;
        while (frame is null && clock.ElapsedMilliseconds < 5000)
        {
            Pump(100);
            frame = pool.TryGetNextFrame();
        }

        Marshal.Release(interop);
        Marshal.Release(dxgiDevice);
        Marshal.Release(context);
        Marshal.Release(device);
        if (frame is null)
        {
            return new { isSupported = true, driver, frame = false };
        }

        using (frame)
        {
            var software = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface).AsTask().GetAwaiter().GetResult();
            var pixels = new byte[software.PixelWidth * software.PixelHeight * 4];
            software.CopyToBuffer(pixels.AsBuffer());
            var bitmap = BitmapSource.Create(software.PixelWidth, software.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, software.PixelWidth * 4);
            SavePng(bitmap, "wgc-frame.png");
            return new { isSupported = true, driver, frame = true, milliseconds = clock.ElapsedMilliseconds, width = software.PixelWidth, height = software.PixelHeight, distinctColors = DistinctColors(bitmap) };
        }
    }

    // Lateness of a 5 ms schedule over 30 s: high-resolution waitable timer, no timeBeginPeriod.
    private static object Timer()
    {
        var timer = Native.CreateWaitableTimerExW(0, 0, 0x2, 0x1F0003);
        if (timer == 0)
        {
            return new { failed = "CreateWaitableTimerExW " + Marshal.GetLastWin32Error() };
        }

        var waitOnly = Measure(timer, 0);
        var waitAndSpin = Measure(timer, 1.0);
        Native.CloseHandle(timer);
        return new { waitOnly, waitAndSpin, processors = Environment.ProcessorCount };
    }

    private static object Measure(nint timer, double spinMs)
    {
        const double periodMs = 5;
        const int count = 3000;
        var late = new double[count];
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            var due = (i + 1) * periodMs;
            var wait = due - clock.Elapsed.TotalMilliseconds - spinMs;
            if (wait > 0)
            {
                var relative = -(long)(wait * 10_000);
                Native.SetWaitableTimer(timer, in relative, 0, 0, 0, false);
                _ = Native.WaitForSingleObject(timer, 1000);
            }

            while (clock.Elapsed.TotalMilliseconds < due)
            {
                Thread.SpinWait(20);
            }

            late[i] = clock.Elapsed.TotalMilliseconds - due;
        }

        Array.Sort(late);
        return new { p50 = Math.Round(late[count / 2], 3), p99 = Math.Round(late[count * 99 / 100], 3), max = Math.Round(late[^1], 3) };
    }

    private static void SavePng(BitmapSource bitmap, string name)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(_out, name));
        encoder.Save(file);
    }

    // 1 means a blank (usually black) capture.
    private static int DistinctColors(BitmapSource bitmap)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixels = new int[converted.PixelWidth * converted.PixelHeight];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        var colors = new HashSet<int>();
        for (var i = 0; i < pixels.Length && colors.Count < 1000; i += 97)
        {
            colors.Add(pixels[i]);
        }

        return colors.Count;
    }
}
