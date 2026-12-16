// Stack probe: Windows.Media.Ocr in an unpackaged self-contained app, and UI Automation timeouts.
// Modes:
//   ocr        - package identity, OCR languages, recognition of a rendered test image
//   uia [short] - IUIAutomation2 timeouts (defaults, or Connection 500 / Transaction 1000 ms) against a hung WPF window
//   hang <s>   - (child of uia) shows a window, then stops pumping messages for <s> seconds after 3 s
// Results: artifacts/stackprobe/<mode>.txt
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

internal static unsafe class Program
{
    private static readonly StringBuilder Log = new();

    private static void W(string s)
    {
        Console.WriteLine(s);
        Log.AppendLine(s);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "ocr";
        if (mode == "hang")
        {
            return Hang(args.Length > 1 ? int.Parse(args[1]) : 40);
        }

        W($"StackProbe {mode} {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        W($"OS {Environment.OSVersion.Version} UBR {Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null)}");
        W($"Runtime {RuntimeInformation.FrameworkDescription}, self-contained dir {AppContext.BaseDirectory}");
        int rc = mode switch
        {
            "ocr" => Ocr(),
            "uia" => Uia(args.Length > 1 ? args[1] : "defaults"),
            _ => Usage(),
        };
        string dir = Path.Combine(FindRepoRoot(), "artifacts", "stackprobe");
        Directory.CreateDirectory(dir);
        string suffix = mode == "uia" && args.Length > 1 ? "-" + args[1] : "";
        File.WriteAllText(Path.Combine(dir, mode + suffix + ".txt"), Log.ToString());
        return rc;
    }

    private static int Usage()
    {
        W("usage: StackProbe ocr | uia [short]");
        return 2;
    }

    private static string FindRepoRoot()
    {
        string? d = AppContext.BaseDirectory;
        while (d != null && !File.Exists(Path.Combine(d, "ReTasked.slnx")))
        {
            d = Path.GetDirectoryName(d);
        }
        return d ?? Environment.CurrentDirectory;
    }

    // ---------------- OCR ----------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);

    private static int Ocr()
    {
        int len = 0;
        int pk = GetCurrentPackageFullName(ref len, null);
        W($"GetCurrentPackageFullName rc={pk} ({(pk == 15700 ? "APPMODEL_ERROR_NO_PACKAGE: unpackaged" : "has package")})");

        W("User profile languages: " + string.Join(", ", Windows.System.UserProfile.GlobalizationPreferences.Languages));
        W("AvailableRecognizerLanguages: " + string.Join(", ", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag)));
        W($"MaxImageDimension: {OcrEngine.MaxImageDimension}");
        foreach (string tag in new[] { "en-US", "pl-PL", "pl" })
        {
            W($"IsLanguageSupported({tag}) = {OcrEngine.IsLanguageSupported(new Language(tag))}");
        }

        var sw = Stopwatch.StartNew();
        OcrEngine? profile = OcrEngine.TryCreateFromUserProfileLanguages();
        W($"TryCreateFromUserProfileLanguages: {(profile == null ? "null" : profile.RecognizerLanguage.LanguageTag)} ({sw.ElapsedMilliseconds} ms)");

        // Polish pangram and digits, written with escapes (ASCII-only source).
        string pl = "Zażółć gęślą jaźń 1234";
        string[] lines =
        {
            "The quick brown fox jumps 0123456789",
            pl,
            "HP 87/100  Gold: 1,250  Level 12",
        };
        SoftwareBitmap bmp = Render(lines, out string pngPath);
        W($"Test image: {pngPath} ({bmp.PixelWidth}x{bmp.PixelHeight})");
        W("Expected lines: " + string.Join(" | ", lines));

        var engines = new List<OcrEngine>();
        if (profile != null)
        {
            engines.Add(profile);
        }
        foreach (Language l in OcrEngine.AvailableRecognizerLanguages)
        {
            if (profile == null || l.LanguageTag != profile.RecognizerLanguage.LanguageTag)
            {
                OcrEngine? e = OcrEngine.TryCreateFromLanguage(l);
                if (e != null)
                {
                    engines.Add(e);
                }
            }
        }
        foreach (OcrEngine e in engines)
        {
            sw.Restart();
            OcrResult r = e.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();
            W($"[{e.RecognizerLanguage.LanguageTag}] {sw.ElapsedMilliseconds} ms, {r.Lines.Count} lines:");
            foreach (OcrLine line in r.Lines)
            {
                W("    " + Escape(line.Text));
            }
        }
        return 0;
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            sb.Append(c < 128 ? c.ToString() : $"\\u{(int)c:x4}");
        }
        return sb.ToString();
    }

    private static SoftwareBitmap Render(string[] lines, out string pngPath)
    {
        const int w = 1000, h = 300;
        var dv = new DrawingVisual();
        using (DrawingContext dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, 200));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 24, 32)), null, new Rect(0, 200, w, 100));
            var face = new Typeface("Segoe UI");
            for (int i = 0; i < lines.Length; i++)
            {
                bool hud = i == lines.Length - 1;
                var ft = new FormattedText(lines[i], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    face, hud ? 22 : 32, hud ? new SolidColorBrush(Color.FromRgb(240, 220, 120)) : Brushes.Black, 1.0);
                dc.DrawText(ft, new Point(20, hud ? 235 : 30 + i * 80));
            }
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        string dir = Path.Combine(FindRepoRoot(), "artifacts", "stackprobe");
        Directory.CreateDirectory(dir);
        pngPath = Path.Combine(dir, "ocr-test.png");
        using (FileStream fs = File.Create(pngPath))
        {
            enc.Save(fs);
        }
        byte[] px = new byte[w * h * 4];
        rtb.CopyPixels(px, w * 4, 0);
        return SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
    }

    // ---------------- UI Automation ----------------

    private static readonly Guid ClsidCuiAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    private static readonly Guid IidIuiAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    private static readonly Guid IidIuiAutomation2 = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");

    // vtable slots: IUnknown 0-2, IUIAutomation 3-57 (ElementFromHandle = 6), IUIAutomation2 58-63.
    private const int SlotElementFromHandle = 6;
    private const int SlotGetConnectionTimeout = 60;
    private const int SlotPutConnectionTimeout = 61;
    private const int SlotGetTransactionTimeout = 62;
    private const int SlotPutTransactionTimeout = 63;
    // IUIAutomationElement: get_CurrentName = 23.
    private const int SlotCurrentName = 23;

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint ctx, in Guid iid, out IntPtr ppv);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coinit);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? cls, string title);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr hwnd);

    private static IntPtr* Vt(IntPtr p) => *(IntPtr**)p;

    private static void Release(IntPtr p)
    {
        if (p != IntPtr.Zero)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(p)[2])(p);
        }
    }

    private static IntPtr CreateUia2()
    {
        int hr = CoCreateInstance(ClsidCuiAutomation8, IntPtr.Zero, 1 /*CLSCTX_INPROC_SERVER*/, IidIuiAutomation, out IntPtr u);
        if (hr < 0)
        {
            throw new COMException("CoCreateInstance CUIAutomation8", hr);
        }
        Guid iid2 = IidIuiAutomation2;
        IntPtr u2;
        hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(u)[0])(u, &iid2, &u2);
        Release(u);
        if (hr < 0)
        {
            throw new COMException("QueryInterface IUIAutomation2", hr);
        }
        return u2;
    }

    private static uint GetU(IntPtr u2, int slot)
    {
        uint v;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Vt(u2)[slot])(u2, &v);
        return hr < 0 ? uint.MaxValue : v;
    }

    private static void PutU(IntPtr u2, int slot, uint v)
    {
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vt(u2)[slot])(u2, v);
        if (hr < 0)
        {
            throw new COMException("put timeout", hr);
        }
    }

    private static int Uia(string arg)
    {
        UiaArg = arg;
        int rc = 0;
        var t = new Thread(() => rc = UiaWorker());
        t.Start();
        t.Join();
        return rc;
    }

    private static int UiaWorker()
    {
        CoInitializeEx(IntPtr.Zero, 0 /*COINIT_MULTITHREADED*/);
        IntPtr u2 = CreateUia2();
        W($"Defaults (fresh CUIAutomation8): ConnectionTimeout={GetU(u2, SlotGetConnectionTimeout)} ms, TransactionTimeout={GetU(u2, SlotGetTransactionTimeout)} ms");
        Release(u2);

        // Timeouts proved to be shared by all CUIAutomation8 objects of a process: one configuration per run.
        bool shortLimits = UiaArg == "short";
        IntPtr u = CreateUia2();
        if (shortLimits)
        {
            PutU(u, SlotPutConnectionTimeout, 500);
            PutU(u, SlotPutTransactionTimeout, 1000);
        }
        IntPtr probe = CreateUia2();
        W($"Configured: Connection={GetU(u, SlotGetConnectionTimeout)} Transaction={GetU(u, SlotGetTransactionTimeout)}; a second fresh object reads Connection={GetU(probe, SlotGetConnectionTimeout)} Transaction={GetU(probe, SlotGetTransactionTimeout)}");
        Release(probe);

        const string title = "StackProbeHungWindow";
        using Process child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "hang 120") { UseShellExecute = false })!;
        IntPtr hwnd = IntPtr.Zero;
        for (int i = 0; i < 100 && hwnd == IntPtr.Zero; i++)
        {
            Thread.Sleep(50);
            hwnd = FindWindowW(null, title);
        }
        if (hwnd == IntPtr.Zero)
        {
            W("Hung window not found");
            child.Kill();
            return 1;
        }

        // 1) element taken while the window still responds (the child hangs 3 s after load)
        var sw = Stopwatch.StartNew();
        IntPtr el;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(u)[SlotElementFromHandle])(u, hwnd, &el);
        W($"Responsive: ElementFromHandle hr=0x{hr:x8} after {sw.ElapsedMilliseconds} ms, name='{Name(el, out _, out _)}'");

        Thread.Sleep(9000); // child stops pumping; Windows marks a window hung after 5 s
        W($"Hung child window 0x{hwnd:x}, IsHungAppWindow={IsHungAppWindow(hwnd)}");

        // 2) a property read on an existing element of the hung window (transaction)
        string n = Name(el, out int hrName, out long msName);
        W($"Hung: get_CurrentName on the old element hr=0x{hrName:x8} after {msName} ms, name='{n}'");
        Release(el);

        // 3) a new connection to the hung window
        sw.Restart();
        hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(u)[SlotElementFromHandle])(u, hwnd, &el);
        W($"Hung: ElementFromHandle hr=0x{hr:x8} after {sw.ElapsedMilliseconds} ms");
        Release(el);
        Release(u);

        try { child.Kill(); } catch (InvalidOperationException) { }
        return 0;
    }

    private static string UiaArg = "";

    private static string Name(IntPtr el, out int hr, out long ms)
    {
        hr = -1;
        ms = 0;
        if (el == IntPtr.Zero)
        {
            return "";
        }
        var sw = Stopwatch.StartNew();
        IntPtr bstr;
        hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt(el)[SlotCurrentName])(el, &bstr);
        ms = sw.ElapsedMilliseconds;
        string name = hr >= 0 && bstr != IntPtr.Zero ? Marshal.PtrToStringBSTR(bstr) : "";
        if (bstr != IntPtr.Zero)
        {
            Marshal.FreeBSTR(bstr);
        }
        return name;
    }

    private static int Hang(int seconds)
    {
        var app = new Application();
        var win = new Window { Title = "StackProbeHungWindow", Width = 300, Height = 120, Content = new System.Windows.Controls.Button { Content = "hung soon" } };
        win.Loaded += (_, _) =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Thread.Sleep(seconds * 1000);
                app.Shutdown();
            };
            timer.Start();
        };
        app.Run(win);
        return 0;
    }
}
