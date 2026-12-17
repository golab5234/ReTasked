using System.Diagnostics;
using System.Windows;
using ReTasked.Core.Diagnostics;
using ReTasked.Core.Recording;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Platform.Diagnostics;
using ReTasked.Platform.Input;

namespace ReTasked.Diagnostics;

/// <summary>Diagnostics: the redacted report (Copy report), the timer test per window state, the input test (SendInput call time,
/// delivery to our hook, sent vs received movement at the current pointer settings), the Input Tester and the input helper.</summary>
public partial class DiagnosticsWindow : Window
{
    private static readonly List<TimerStats> Timers = [];
    private static readonly List<InputMeasurement> Inputs = [];
    private readonly MacroSession? _session;
    private readonly HookThread? _hooks;
    private readonly Redactor _redactor = Redactor.ForCurrentUser();

    public DiagnosticsWindow(MacroSession? session, HookThread? hooks)
    {
        InitializeComponent();
        _session = session;
        _hooks = hooks;
        InputButton.IsEnabled = session is not null;
        HelperButton.IsEnabled = session is not null;
        Refresh();
    }

    /// <summary>The user asked for the elevated input helper (the app asks for consent and starts it).</summary>
    public event EventHandler? HelperRequested;

    public FrameworkElement SnapshotRoot => Root;

    public string ReportTextValue => ReportText.Text;

    public void Refresh()
    {
        List<TimerStats> timers;
        List<InputMeasurement> inputs;
        lock (Timers)
        {
            timers = [.. Timers];
            inputs = [.. Inputs];
        }

        ReportText.Text = DiagnosticsCollector.Collect(_session, _hooks, _session?.HelperConnected == true, timers, inputs).ToText(_redactor);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        Refresh();
        Clipboard.SetText(ReportText.Text);
    }

    private void OnTester(object sender, RoutedEventArgs e)
    {
        if (_session is not null)
        {
            new InputTesterWindow(_session) { Owner = this }.Show();
        }
    }

    private void OnHelper(object sender, RoutedEventArgs e) => HelperRequested?.Invoke(this, EventArgs.Empty);

    private async void OnTimer(object sender, RoutedEventArgs e)
    {
        TimerButton.IsEnabled = false;
        StatusText.Text = Loc.Get("Diag.Busy");
        var windows = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToList();
        try
        {
            foreach (var state in new[] { "visible", "minimised", "hidden" })
            {
                foreach (var w in windows)
                {
                    if (state == "minimised")
                    {
                        w.WindowState = WindowState.Minimized;
                    }
                    else if (state == "hidden")
                    {
                        w.Hide();
                    }
                }

                var late = await Task.Run(() => SystemProbe.MeasureTimer(TimeSpan.FromSeconds(3)));
                lock (Timers)
                {
                    Timers.RemoveAll(t => t.State == state);
                    Timers.Add(TimerStats.From(state, late, Stopwatch.Frequency));
                }
            }
        }
        finally
        {
            foreach (var w in windows)
            {
                w.Show();
                w.WindowState = WindowState.Normal;
            }

            Activate();
            TimerButton.IsEnabled = true;
            StatusText.Text = string.Empty;
            Refresh();
        }
    }

    private async void OnInput(object sender, RoutedEventArgs e)
    {
        if (_session is not { } session)
        {
            return;
        }

        InputButton.IsEnabled = false;
        try
        {
            var m = await Task.Run(() => MeasureInput(session));
            lock (Timers)
            {
                Inputs.RemoveAll(i => i.PointerSpeed == m.PointerSpeed && i.EnhancePrecision == m.EnhancePrecision);
                Inputs.Add(m);
            }
        }
        finally
        {
            InputButton.IsEnabled = true;
            Refresh();
        }
    }

    /// <summary>50 zero moves for latency, then +40 px and back for sent vs received movement. Moves the cursor 40 px and back.</summary>
    private static InputMeasurement MeasureInput(MacroSession session)
    {
        var signature = new InputSignature(session.SignatureNonce);
        using var arrived = new AutoResetEvent(false);
        long lastQpc = 0;
        var rawSum = 0;
        void OnHook(HookRecord r)
        {
            if (r.Kind == HookKind.Mouse && r.IsInjected && signature.MatchesMouse(r.ExtraInfo))
            {
                Interlocked.Exchange(ref lastQpc, r.Qpc);
                arrived.Set();
            }
        }

        void OnRaw(RawMouseReport r)
        {
            if (r.ExtraInfo == signature.Nonce && !r.Absolute)
            {
                Interlocked.Add(ref rawSum, r.X);
            }
        }

        session.HookTap += OnHook;
        session.RawTap += OnRaw;
        try
        {
            var calls = new List<long>();
            var delivery = new List<long>();
            var lost = 0;
            for (var i = 0; i < 50; i++)
            {
                arrived.Reset();
                var t0 = Stopwatch.GetTimestamp();
                calls.Add(session.InjectMoveForDiagnostics(0, 0));
                if (arrived.WaitOne(200))
                {
                    delivery.Add(Interlocked.Read(ref lastQpc) - t0);
                }
                else
                {
                    lost++;
                }
            }

            var mouse = SystemProbe.Mouse();
            var before = SystemProbe.CursorPos();
            Interlocked.Exchange(ref rawSum, 0);
            session.InjectMoveForDiagnostics(40, 0);
            Thread.Sleep(200);
            var after = SystemProbe.CursorPos();
            var raw = Interlocked.CompareExchange(ref rawSum, 0, 0);
            session.InjectMoveForDiagnostics(-40, 0);
            return new InputMeasurement(
                mouse.Speed,
                mouse.EnhancePrecision,
                40,
                raw,
                after.X - before.X,
                DiagnosticsCollector.Percentile(calls, 0.5),
                DiagnosticsCollector.Percentile(delivery, 0.5),
                DiagnosticsCollector.Percentile(delivery, 0.99),
                lost);
        }
        finally
        {
            session.HookTap -= OnHook;
            session.RawTap -= OnRaw;
        }
    }
}
