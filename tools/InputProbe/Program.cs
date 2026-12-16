using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static InputProbe.N;

namespace InputProbe;

// Throwaway measurement tool, NOT production code. Output goes to artifacts/inputprobe/.
//   listen <seconds> [prefix]  LL hooks + Raw Input sink (RIDEV_INPUTSINK) + RegisterHotKey F9/F10/F12, CSV log
//   selftest                   listen while injecting relative moves (8 kHz) and F9/F12 with our signature
//   debugf12                   run "listen" under a debug loop (debugger attached) and inject F12
//   hdr                        HDR state per display + DXGI FP16 capture vs GDI pixel values
//   game <label>               10 s countdown (focus the game), then: relative turn right and back, absolute moves,
//                              Space held 5 / 50 / 100 ms; F12 aborts; result in artifacts/inputprobe/game-<label>.txt
internal static unsafe class Program
{
    struct Ev { public long T; public int Src, A, B, C, D, E; public long X, H; }

    static readonly string[] SrcName = ["", "hookK", "hookM", "rawM", "rawK", "hotkey", "fg", "quns"];
    static readonly Ev[] Evs = new Ev[4_000_000];
    static int count, wmInput;
    static readonly HookProc KbProc = KbHook, MsProc = MsHook; // static fields keep delegates alive (GC)
    static bool swallowF12;
    static long Sig = 0x5254534B00000000 | (uint)Random.Shared.Next(); // "RTSK" + session nonce (--sig passes it to a child)
    static readonly byte* Rb = (byte*)NativeMemory.AlignedAlloc(1 << 16, 16);
    static readonly ManualResetEventSlim Ready = new();
    static readonly List<(string Name, long T0, long T1, int Sent, long SumDx)> Phases = [];
    static readonly string Dir = Path.Combine("artifacts", "inputprobe");

    static int Main(string[] a)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        SetProcessDpiAwarenessContext(-4); // PerMonitorV2
        Directory.CreateDirectory(Dir);
        int si = Array.IndexOf(a, "--sig");
        if (si >= 0) Sig = Convert.ToInt64(a[si + 1], 16);
        string mode = a.Length > 0 ? a[0] : "";
        string text = mode switch
        {
            "listen" => Listen(int.Parse(a[1]), a.Length > 2 && !a[2].StartsWith("--") ? a[2] : Path.Combine(Dir, "listen"), a.Contains("--swallow")),
            "selftest" => SelfTest(),
            "debugf12" => DebugF12(),
            "hdr" => Hdr(),
            "game" => Game(a.Length > 1 ? a[1] : "run"),
            _ => "usage: InputProbe listen <seconds> [prefix] [--swallow] | selftest | debugf12 | hdr | game <label>",
        };
        Console.WriteLine(text);
        return 0;
    }

    static double Ms(long t) => t * 1000.0 / Stopwatch.Frequency;

    static void Add(int src, int a, int b, int c, int d, long x, int e = 0, long h = -1)
    {
        if (count < Evs.Length) Evs[count++] = new Ev { T = Stopwatch.GetTimestamp(), Src = src, A = a, B = b, C = c, D = d, E = e, X = x, H = h };
    }

    static nint KbHook(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var k = (KbdLL*)l;
            Add(1, (int)k->Vk, (int)k->Scan, (int)k->Flags, (int)w, k->Extra);
            if (swallowF12 && k->Vk == 0x7B && k->Extra == Sig) return 1; // keep our own F12 away from the foreground app
        }
        return CallNextHookEx(0, code, w, l);
    }

    static nint MsHook(int code, nint w, nint l)
    {
        if (code >= 0) { var m = (MsLL*)l; Add(2, m->X, m->Y, (int)m->Flags, (int)w, m->Extra, (int)m->Data); }
        return CallNextHookEx(0, code, w, l);
    }

    static void Parse(byte* p)
    {
        uint type = *(uint*)p;
        int sink = (int)*(long*)(p + 16); // RIM_INPUT 0 / RIM_INPUTSINK 1
        byte* d = p + 24;
        if (type == 0) Add(3, *(int*)(d + 12), *(int*)(d + 16), *(ushort*)d | (*(ushort*)(d + 4) << 16), sink, *(uint*)(d + 20), *(short*)(d + 6), *(long*)(p + 8));
        else if (type == 1) Add(4, *(ushort*)(d + 6), *(ushort*)d, *(ushort*)(d + 2), sink, *(uint*)(d + 12), 0, *(long*)(p + 8));
    }

    static void ReadRaw(nint h)
    {
        wmInput++;
        uint size = 1 << 16;
        uint r = GetRawInputData(h, 0x10000003, Rb, ref size, 24); // the current WM_INPUT first
        if (r != uint.MaxValue && r > 0) Parse(Rb);
        while (true) // then drain the queue in batches
        {
            uint sz = 1 << 16;
            uint n = GetRawInputBuffer(Rb, ref sz, 24);
            if (n == 0 || n == uint.MaxValue) break;
            byte* p = Rb;
            for (uint i = 0; i < n; i++) { Parse(p); p += (*(uint*)(p + 4) + 7) & ~7u; }
        }
    }

    static string Listen(int seconds, string prefix, bool swallow)
    {
        swallowF12 = swallow;
        var sb = new StringBuilder();
        sb.AppendLine($"InputProbe listen {seconds} s, debugger attached: {IsDebuggerPresent()}, pid {Environment.ProcessId}");
        nint hwnd = CreateWindowExW(0, "STATIC", "InputProbe", 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var rid = new[] { new RawInputDevice { UsagePage = 1, Usage = 2, Flags = 0x100, Target = hwnd }, new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 0x100, Target = hwnd } };
        sb.AppendLine($"RegisterRawInputDevices(INPUTSINK): {RegisterRawInputDevices(rid, 2, (uint)sizeof(RawInputDevice))} err {Marshal.GetLastWin32Error()}");
        foreach (var (id, vk, name) in new[] { (1, 0x78u, "F9"), (2, 0x79u, "F10"), (3, 0x7Bu, "F12") })
            sb.AppendLine($"RegisterHotKey {name} MOD_NOREPEAT: {RegisterHotKey(hwnd, id, 0x4000, vk)} err {Marshal.GetLastWin32Error()}");
        nint mod = GetModuleHandleW(0);
        nint kh = SetWindowsHookExW(13, KbProc, mod, 0), mh = SetWindowsHookExW(14, MsProc, mod, 0);
        sb.AppendLine($"hooks: keyboard {kh != 0}, mouse {mh != 0}");
        uint speed = 0; int* acc = stackalloc int[3];
        SystemParametersInfoW(0x70, 0, &speed, 0); SystemParametersInfoW(0x03, 0, acc, 0);
        sb.AppendLine($"mouse speed {speed}, thresholds {acc[0]},{acc[1]} enhance-precision {acc[2]}; LowLevelHooksTimeout {Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "LowLevelHooksTimeout", "absent (default)")}");
        SetTimer(hwnd, 1, 50, 0);
        long start = Stopwatch.GetTimestamp(), end = start + seconds * Stopwatch.Frequency;
        nint lastFg = -1; int lastQ = -1;
        Ready.Set();
        while (GetMessageW(out var m, 0, 0, 0) > 0)
        {
            if (m.Message == 0x00FF) ReadRaw(m.LParam);
            else if (m.Message == 0x0312) Add(5, (int)m.WParam, 0, 0, 0, 0);
            else if (m.Message == 0x0113)
            {
                nint fg = GetForegroundWindow();
                if (fg != lastFg) { GetWindowThreadProcessId(fg, out int pid); Add(6, pid, 0, 0, 0, fg); lastFg = fg; }
                if (SHQueryUserNotificationState(out int q) == 0 && q != lastQ) { Add(7, q, 0, 0, 0, 0); lastQ = q; }
                if (Stopwatch.GetTimestamp() > end) break;
            }
            DispatchMessageW(in m);
        }
        KillTimer(hwnd, 1); UnhookWindowsHookEx(kh); UnhookWindowsHookEx(mh);
        for (int id = 1; id <= 3; id++) UnregisterHotKey(hwnd, id);
        DestroyWindow(hwnd);
        WriteCsv(prefix + ".csv", start);
        Summarize(sb, start);
        File.WriteAllText(prefix + ".txt", sb.ToString());
        return sb.ToString();
    }

    static void WriteCsv(string path, long start)
    {
        using var w = new StreamWriter(path);
        w.WriteLine("t_ms,src,a,b,c,d,e,extra");
        for (int i = 0; i < count; i++)
        {
            var e = Evs[i];
            w.WriteLine($"{Ms(e.T - start):F3},{SrcName[e.Src]},{e.A},{e.B},{e.C},{e.D},{e.E},0x{e.X:X}");
        }
    }

    static void Summarize(StringBuilder sb, long start)
    {
        var all = Evs.AsSpan(0, count).ToArray();
        int Cnt(Func<Ev, bool> f) => all.Count(f);
        bool Move(Ev e) => e.Src == 3 && (e.C & 0x1) == 0 && (e.A != 0 || e.B != 0);
        sb.AppendLine($"WM_INPUT messages {wmInput}, raw mouse records {Cnt(e => e.Src == 3)} (sink {Cnt(e => e.Src == 3 && e.D == 1)}), raw key records {Cnt(e => e.Src == 4)}");
        sb.AppendLine($"hook keys {Cnt(e => e.Src == 1)} (injected {Cnt(e => e.Src == 1 && (e.C & 0x10) != 0)}, ours {Cnt(e => e.Src == 1 && e.X == Sig)}), hook mouse moves {Cnt(e => e.Src == 2 && e.D == 0x200)} (injected {Cnt(e => e.Src == 2 && (e.C & 1) != 0)})");
        sb.AppendLine($"raw move sum dx {all.Where(Move).Sum(e => (long)e.A)}, dy {all.Where(Move).Sum(e => (long)e.B)}, NOCOALESCE {Cnt(e => e.Src == 3 && (e.C & 0x8) != 0)}, raw extra == our nonce {Cnt(e => e.Src == 3 && (uint)e.X == (uint)Sig)}, wheel records {Cnt(e => e.Src == 3 && ((e.C >> 16) & 0xC00) != 0)}, raw hDevice == 0: mouse {Cnt(e => e.Src == 3 && e.H == 0)} key {Cnt(e => e.Src == 4 && e.H == 0)}");
        sb.AppendLine($"F12 in hook: down {Cnt(e => e.Src == 1 && e.A == 0x7B && (e.D == 0x100 || e.D == 0x104))}, up {Cnt(e => e.Src == 1 && e.A == 0x7B && (e.D == 0x101 || e.D == 0x105))}; hotkey events F9 {Cnt(e => e.Src == 5 && e.A == 1)}, F10 {Cnt(e => e.Src == 5 && e.A == 2)}, F12 {Cnt(e => e.Src == 5 && e.A == 3)}");
        foreach (var e in all.Where(e => e.Src == 6))
        {
            string name; try { name = Process.GetProcessById(e.A).ProcessName; } catch (ArgumentException) { name = "?"; }
            sb.AppendLine($"  {Ms(e.T - start) / 1000:F1} s foreground: {name} (pid {e.A})");
        }
        foreach (var e in all.Where(e => e.Src == 7)) sb.AppendLine($"  {Ms(e.T - start) / 1000:F1} s SHQueryUserNotificationState {e.A} (3 = D3D fullscreen)");
        sb.AppendLine("per second (rawM records / hook moves): " + string.Join(" ", all.Where(e => e.Src is 2 or 3).GroupBy(e => (int)(Ms(e.T - start) / 1000))
            .OrderBy(g => g.Key).Select(g => $"{g.Key}s:{g.Count(e => e.Src == 3)}/{g.Count(e => e.Src == 2)}")));
        foreach (var p in Phases)
        {
            var ph = all.Where(e => e.T >= p.T0 && e.T <= p.T1 + Stopwatch.Frequency / 20).ToArray();
            sb.AppendLine($"phase {p.Name}: sent {p.Sent} (sum dx {p.SumDx}) in {Ms(p.T1 - p.T0):F1} ms -> raw records {ph.Count(e => e.Src == 3)}, raw sum dx {ph.Where(Move).Sum(e => (long)e.A)}, raw NOCOALESCE {ph.Count(e => e.Src == 3 && (e.C & 8) != 0)}, hook moves {ph.Count(e => e.Src == 2)}, hook ours (low 32 bits) {ph.Count(e => e.Src == 2 && (uint)e.X == (uint)Sig)}");
        }
    }

    static void SendMoves(string name, int n, int dx, uint extraFlags)
    {
        var lat = new double[n];
        long t0 = Stopwatch.GetTimestamp(), step = Stopwatch.Frequency / 8000, sum = 0; int ok = 0;
        for (int i = 0; i < n; i++)
        {
            while (Stopwatch.GetTimestamp() < t0 + i * step) { }
            var inp = new Input { Type = 0, Dx = dx, MouseFlags = 0x1 | extraFlags, MouseExtra = Sig };
            long s = Stopwatch.GetTimestamp();
            ok += (int)SendInput(1, &inp, sizeof(Input));
            lat[i] = Ms(Stopwatch.GetTimestamp() - s); sum += dx;
        }
        Phases.Add((name, t0, Stopwatch.GetTimestamp(), ok, sum));
        Array.Sort(lat);
        Console.WriteLine($"{name}: SendInput accepted {ok}/{n}, latency with our hooks p50 {lat[n / 2]:F3} ms p99 {lat[n * 99 / 100]:F3} ms max {lat[n - 1]:F3} ms");
    }

    static void SendKey(ushort vk)
    {
        foreach (uint up in new[] { 0u, 2u })
        {
            var inp = new Input { Type = 1, Vk = vk, KeyFlags = up, KeyExtra = Sig };
            Console.WriteLine($"SendInput vk 0x{vk:X} {(up == 0 ? "down" : "up")}: {SendInput(1, &inp, sizeof(Input))}");
        }
    }

    static string SelfTest()
    {
        string text = "";
        var t = new Thread(() => text = Listen(4, Path.Combine(Dir, "selftest"), true));
        t.Start(); Ready.Wait(); Thread.Sleep(400);
        GetCursorPos(out long c0);
        SendMoves("move+1 plain", 1000, 1, 0); Thread.Sleep(300);
        SendMoves("move-1 plain", 1000, -1, 0); Thread.Sleep(300);
        SendMoves("move+1 NOCOALESCE", 1000, 1, 0x2000); Thread.Sleep(300);
        SendMoves("move-1 NOCOALESCE", 1000, -1, 0x2000); Thread.Sleep(300);
        GetCursorPos(out long c1);
        Console.WriteLine($"cursor x before {(int)c0}, after {(int)c1}");
        SendKey(0x78); Thread.Sleep(100); SendKey(0x7B);
        t.Join();
        return text;
    }

    static bool aborted;

    // Waits until an absolute QPC deadline; spins in the last 20 ms. F12 sets 'aborted'.
    static void WaitUntil(long deadline)
    {
        while (Stopwatch.GetTimestamp() < deadline && !aborted)
        {
            if ((GetAsyncKeyState(0x7B) & 0x8000) != 0) aborted = true;
            if (deadline - Stopwatch.GetTimestamp() > Stopwatch.Frequency / 50) Thread.Sleep(1);
        }
    }

    static long After(double ms) => Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000);

    static string Foreground()
    {
        nint w = GetForegroundWindow();
        GetWindowThreadProcessId(w, out int pid);
        string name = "?";
        try { name = Process.GetProcessById(pid).ProcessName; } catch (ArgumentException) { } catch (InvalidOperationException) { }
        int* ci = stackalloc int[6]; ci[0] = 24;
        bool ciOk = GetCursorInfo(ci);
        int* rc = stackalloc int[4];
        GetClipCursor(rc);
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        bool clipped = rc[0] != vx || rc[1] != vy || rc[2] != vx + vw || rc[3] != vy + vh;
        GetCursorPos(out long p);
        SHQueryUserNotificationState(out int quns);
        return $"fg pid {pid} {name}, cursor showing {(ciOk ? ((ci[1] & 1) != 0).ToString() : "?")}, clip ({rc[0]},{rc[1]})-({rc[2]},{rc[3]}) clipped {clipped}, cursor ({(int)p},{(int)(p >> 32)}), quns {quns}";
    }

    static int SendRel(int n, int dx, double stepMs)
    {
        long t0 = Stopwatch.GetTimestamp(); int ok = 0;
        for (int i = 0; i < n && !aborted; i++)
        {
            WaitUntil(t0 + (long)(i * stepMs * Stopwatch.Frequency / 1000));
            var inp = new Input { Type = 0, Dx = dx, MouseFlags = 0x1, MouseExtra = Sig };
            ok += (int)SendInput(1, &inp, sizeof(Input));
        }
        return ok;
    }

    static int SendAbs(int x0, int y0, int n, int stepPx, double stepMs)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        long t0 = Stopwatch.GetTimestamp(); int ok = 0;
        for (int i = 0; i < n && !aborted; i++)
        {
            WaitUntil(t0 + (long)(i * stepMs * Stopwatch.Frequency / 1000));
            int x = x0 + (i < n / 2 ? i : n - i) * stepPx;
            var inp = new Input { Type = 0, Dx = (int)((x - vx) * 65535L / (vw - 1)), Dy = (int)((y0 - vy) * 65535L / (vh - 1)), MouseFlags = 0x1 | 0x8000 | 0x4000, MouseExtra = Sig };
            ok += (int)SendInput(1, &inp, sizeof(Input));
        }
        return ok;
    }

    static void Key(ushort vk, ushort scan, bool down)
    {
        var inp = new Input { Type = 1, Vk = vk, Scan = scan, KeyFlags = down ? 0u : 2u, KeyExtra = Sig };
        SendInput(1, &inp, sizeof(Input));
    }

    static string Game(string label)
    {
        var sb = new StringBuilder();
        void Log(string s) { Console.WriteLine(s); sb.AppendLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); }
        Log($"game probe '{label}': focus the game window now (click into it, cursor captured). Start in 10 s. F12 aborts.");
        WaitUntil(After(10_000));
        bool spaceDown = false;
        try
        {
            Log("start: " + Foreground());
            Console.Beep(880, 120);
            Log($"phase 1 relative: 300 x dx +4 every 4 ms -> accepted {SendRel(300, 4, 4)} (expected: smooth turn right)");
            WaitUntil(After(1500));
            Log($"phase 2 relative: 300 x dx -4 every 4 ms -> accepted {SendRel(300, -4, 4)} (expected: back to the start direction)");
            Log("after relative: " + Foreground());
            WaitUntil(After(2000));
            Console.Beep(660, 120);
            GetCursorPos(out long p);
            Log($"phase 3 absolute: 100 moves from ({(int)p},{(int)(p >> 32)}) +4 px each way every 4 ms -> accepted {SendAbs((int)p, (int)(p >> 32), 100, 4, 4)} (watch: camera jump)");
            Log("after absolute: " + Foreground());
            foreach (int hold in new[] { 5, 50, 100 })
            {
                WaitUntil(After(1500));
                if (aborted) break;
                long d = Stopwatch.GetTimestamp();
                Key(0x20, 0x39, true); spaceDown = true;
                WaitUntil(After(hold));
                Key(0x20, 0x39, false); spaceDown = false;
                Log($"phase Space hold {hold} ms (measured {Ms(Stopwatch.GetTimestamp() - d):F1} ms) (watch: did it jump?)");
            }
            Log("end: " + Foreground());
        }
        finally
        {
            if (spaceDown) Key(0x20, 0x39, false);
        }
        if (aborted) Log("aborted with F12");
        string path = Path.Combine(Dir, $"game-{label}.txt");
        File.WriteAllText(path, sb.ToString());
        return "written " + path;
    }

    static string DebugF12()
    {
        string prefix = Path.Combine(Dir, "debugf12"), log = "";
        var dbg = new Thread(() =>
        {
            var si = new StartupInfo { Cb = sizeof(StartupInfo) };
            if (!CreateProcessW(null, $"\"{Environment.ProcessPath}\" listen 7 {prefix} --swallow --sig {Sig:X}", 0, 0, false, 0x2 | 0x08000000, 0, Environment.CurrentDirectory, ref si, out var pi))
            { log = $"CreateProcess failed {Marshal.GetLastWin32Error()}"; Ready.Set(); return; }
            Ready.Set();
            byte* ev = stackalloc byte[256];
            int events = 0;
            while (WaitForDebugEvent(ev, 0xFFFFFFFF))
            {
                uint code = *(uint*)ev, status = 0x00010002; // DBG_CONTINUE
                events++;
                if (code is 3 or 6) CloseHandle(*(nint*)(ev + 16)); // CREATE_PROCESS / LOAD_DLL file handle
                if (code == 1 && *(uint*)(ev + 16) != 0x80000003) status = 0x80010001; // pass non-breakpoint exceptions on
                ContinueDebugEvent(*(int*)(ev + 4), *(int*)(ev + 8), status);
                if (code == 5) break;
            }
            log = $"debug loop handled {events} events";
            CloseHandle(pi.Process); CloseHandle(pi.Thread);
        });
        dbg.Start(); Ready.Wait();
        Thread.Sleep(3500); SendKey(0x7B); Thread.Sleep(500); SendKey(0x7B);
        dbg.Join();
        return log + Environment.NewLine + (File.Exists(prefix + ".txt") ? File.ReadAllText(prefix + ".txt") : "no child summary");
    }

    static int Info(byte* b, int type, int size, long luid, uint id)
    {
        new Span<byte>(b, 512).Clear();
        *(int*)b = type; *(int*)(b + 4) = size; *(long*)(b + 8) = luid; *(uint*)(b + 16) = id;
        return DisplayConfigGetDeviceInfo(b);
    }

    static string Hdr()
    {
        var sb = new StringBuilder();
        var white = new Dictionary<string, double>();
        GetDisplayConfigBufferSizes(2, out uint np, out uint nm);
        byte* paths = stackalloc byte[(int)np * 72], modes = stackalloc byte[(int)nm * 64], b = stackalloc byte[512];
        sb.AppendLine($"QueryDisplayConfig: {QueryDisplayConfig(2, ref np, paths, ref nm, modes, 0)}, paths {np}");
        for (int i = 0; i < np; i++)
        {
            byte* s = paths + i * 72, t = s + 20;
            long sl = *(long*)s, tl = *(long*)t; uint sid = *(uint*)(s + 8), tid = *(uint*)(t + 8);
            Info(b, 1, 84, sl, sid); string gdi = new((char*)(b + 20));
            Info(b, 2, 420, tl, tid); string mon = new((char*)(b + 36));
            int r9 = Info(b, 9, 32, tl, tid); uint v9 = *(uint*)(b + 20), enc = *(uint*)(b + 24), bpc = *(uint*)(b + 28);
            int r11 = Info(b, 11, 24, tl, tid); double nits = *(uint*)(b + 20) / 1000.0 * 80;
            int r15 = Info(b, 15, 36, tl, tid); uint v15 = *(uint*)(b + 20), cm = *(uint*)(b + 32);
            white[gdi] = nits;
            sb.AppendLine($"{gdi} '{mon}' {*(uint*)(t + 28)}/{*(uint*)(t + 32)} Hz: advColor(9) hr {r9} supported {v9 & 1} enabled {(v9 >> 1) & 1} encoding {enc} bpc {bpc}; SDR white(11) hr {r11} {nits:F0} nits; advColor2(15) hr {r15} value 0x{v15:X} activeColorMode {cm} (0 SDR, 1 WCG, 2 HDR)");
        }
        CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out nint fac);
        nint ad;
        byte* d = stackalloc byte[152];
        for (uint ai = 0; ((delegate* unmanaged<nint, uint, nint*, int>)M(fac, 12))(fac, ai, &ad) == 0; ai++)
        {
            nint o;
            for (uint oi = 0; ((delegate* unmanaged<nint, uint, nint*, int>)M(ad, 7))(ad, oi, &o) == 0; oi++)
            {
                if (QI(o, new Guid("068346e8-aaec-4b84-add7-137f513f77a1"), out nint o6) != 0) { sb.AppendLine("no IDXGIOutput6"); Release(o); continue; }
                ((delegate* unmanaged<nint, byte*, int>)M(o6, 27))(o6, d);
                string name = new((char*)d); int* rc = (int*)(d + 64);
                uint hw = 0; int hrHw = ((delegate* unmanaged<nint, uint*, int>)M(o6, 28))(o6, &hw);
                sb.AppendLine($"DXGI {name} rect {rc[0]},{rc[1]},{rc[2]},{rc[3]} bpc {*(uint*)(d + 96)} colorSpace {*(uint*)(d + 100)} (12 = G2084 HDR) lum min {*(float*)(d + 136)} max {*(float*)(d + 140)} fullframe {*(float*)(d + 144)}; hw composition hr {hrHw} flags {hw}");
                Capture(sb, ad, o6, rc, white.GetValueOrDefault(name, 80));
                Release(o6); Release(o);
            }
            Release(ad);
        }
        Release(fac);
        File.WriteAllText(Path.Combine(Dir, "hdr.txt"), sb.ToString());
        return sb.ToString();
    }

    static void Capture(StringBuilder sb, nint ad, nint o6, int* rc, double sdrNits)
    {
        if (D3D11CreateDevice(ad, 0, 0, 0x20, 0, 0, 7, out nint dev, out _, out nint ctx) != 0) { sb.AppendLine("  D3D11CreateDevice failed"); return; }
        int* fmts = stackalloc int[] { 10, 87 }; // R16G16B16A16_FLOAT, B8G8R8A8_UNORM
        nint dup, res = 0, tex, stg = 0;
        int hr = ((delegate* unmanaged<nint, nint, uint, uint, int*, nint*, int>)M(o6, 26))(o6, dev, 0, 2, fmts, &dup);
        if (hr != 0) { sb.AppendLine($"  DuplicateOutput1 hr 0x{hr:X}"); Release(ctx); Release(dev); return; }
        byte* fi = stackalloc byte[64];
        int tries = 0;
        do // the first frames can be empty (LastPresentTime 0): wait for a presented one
        {
            if (tries > 0 && hr == 0) { Release(res); ((delegate* unmanaged<nint, int>)M(dup, 14))(dup); }
            hr = ((delegate* unmanaged<nint, uint, byte*, nint*, int>)M(dup, 8))(dup, 250, fi, &res);
        } while (++tries < 40 && (hr != 0 || *(long*)fi == 0));
        sb.AppendLine($"  acquire tries {tries}, last present time {*(long*)fi}");
        if (hr == 0 &&QI(res, new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), out tex) == 0)
        {
            uint* td = stackalloc uint[11];
            ((delegate* unmanaged<nint, uint*, void>)M(tex, 10))(tex, td);
            uint fmt = td[4];
            td[2] = 1; td[3] = 1; td[7] = 3; td[8] = 0; td[9] = 0x20000; td[10] = 0; // staging, CPU read
            hr = ((delegate* unmanaged<nint, uint*, nint, nint*, int>)M(dev, 5))(dev, td, 0, &stg);
            ((delegate* unmanaged<nint, nint, nint, void>)M(ctx, 47))(ctx, stg, tex);
            byte* map = stackalloc byte[16];
            hr = ((delegate* unmanaged<nint, nint, uint, uint, uint, byte*, int>)M(ctx, 14))(ctx, stg, 0, 1, 0, map);
            byte* data = *(byte**)map; uint pitch = *(uint*)(map + 8);
            nint dc = GetDC(0);
            int maxDiff = 0, over = 0, pts = 0, near = 0;
            var lines = new StringBuilder();
            for (int gy = 1; gy <= 7; gy++)
                for (int gx = 1; gx <= 7; gx++)
                {
                    int x = (int)(td[0] * gx / 8), y = (int)(td[1] * gy / 8);
                    uint g = GetPixel(dc, rc[0] + x, rc[1] + y);
                    int[] gdi = [(int)(g & 0xFF), (int)((g >> 8) & 0xFF), (int)((g >> 16) & 0xFF)], cap = new int[3];
                    string raw;
                    if (fmt == 10)
                    {
                        Half* px = (Half*)(data + y * pitch + x * 8);
                        float[] v = [(float)px[0], (float)px[1], (float)px[2]];
                        for (int k = 0; k < 3; k++)
                        {
                            double lin = v[k] * 80 / sdrNits; if (lin > 1.0001) over++;
                            lin = Math.Clamp(lin, 0, 1);
                            cap[k] = (int)Math.Round(255 * (lin <= 0.0031308 ? 12.92 * lin : 1.055 * Math.Pow(lin, 1 / 2.4) - 0.055));
                        }
                        raw = $"fp16 {v[0]:F4},{v[1]:F4},{v[2]:F4}";
                    }
                    else { byte* px = data + y * pitch + x * 4; cap = [px[2], px[1], px[0]]; raw = "bgra8"; }
                    int diff = Enumerable.Range(0, 3).Max(k => Math.Abs(cap[k] - gdi[k]));
                    maxDiff = Math.Max(maxDiff, diff); pts++; if (diff <= 1) near++;
                    if (gy == 4) lines.AppendLine($"    ({x},{y}) {raw} -> {cap[0]},{cap[1]},{cap[2]} gdi {gdi[0]},{gdi[1]},{gdi[2]} diff {diff}");
                }
            ReleaseDC(0, dc);
            ((delegate* unmanaged<nint, nint, uint, void>)M(ctx, 15))(ctx, stg, 0);
            sb.AppendLine($"  capture format {fmt} (10 = FP16, 87 = BGRA8) {td[0]}x{td[1]}, SDR white {sdrNits:F0} nits, {pts} points, within +-1: {near}, max |capture->sRGB8 - GDI| = {maxDiff}, channels above SDR white {over}");
            sb.Append(lines);
            Release(stg); Release(tex); Release(res);
            ((delegate* unmanaged<nint, int>)M(dup, 14))(dup);
        }
        else sb.AppendLine($"  AcquireNextFrame hr 0x{hr:X}");
        Release(dup); Release(ctx); Release(dev);
    }
}
