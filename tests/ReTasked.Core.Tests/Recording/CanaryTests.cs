using System.Text;
using ReTasked.Core.Diagnostics;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using ReTasked.Core.Storage;
using ReTasked.Core.Tests.Storage;
using Xunit;

namespace ReTasked.Core.Tests.Recording;

/// <summary>The canary: a marker typed into a password field during recording must not appear in the macro, the working draft,
/// the recording history, the diagnostic report or the error log.</summary>
public sealed class CanaryTests : IDisposable
{
    private const long F = 1000; // 1 tick = 1 ms
    private const string Marker = "CANARY";
    private static readonly MonitorLayout Layout = new([new MonitorInfo(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), 96, true)]);
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private static long Type(PrivacyGate gate, string text, long t)
    {
        foreach (var c in text)
        {
            gate.AddHook(HookRecord.Key(t, c, 0x10 + (c % 40), down: true), t);
            gate.AddHook(HookRecord.Key(t + 30, c, 0x10 + (c % 40), down: false), t + 30);
            t += 60;
        }

        return t;
    }

    private static bool ContainsSequence(IReadOnlyList<int> haystack, IReadOnlyList<int> needle)
    {
        for (var i = 0; i + needle.Count <= haystack.Count; i++)
        {
            if (needle.Select((v, j) => haystack[i + j] == v).All(b => b))
            {
                return true;
            }
        }

        return false;
    }

    [Theory]
    [InlineData(false)] // focus event arrives before the first key
    [InlineData(true)] // race: the first keys arrive before UIA reports the password field
    public void M1_018_Canary_never_in_macro_draft_history_report_or_log(bool race)
    {
        var recorder = new Recorder(F, 0, Layout, MouseRecordMode.Desktop);
        var gate = new PrivacyGate(F, 0) { HookOut = r => recorder.AddHook(r) };
        var draft = new DraftStore(_tmp.Sub("draft"));
        Macro Snapshot()
        {
            var m = new Macro { Name = "Recording" };
            m.Actions.AddRange(recorder.Actions);
            return m;
        }

        gate.Classified(10, FocusClass.Normal, 1);
        var t = Type(gate, "OK", 100);
        draft.Tick(t, Snapshot);
        draft.WaitIdle();
        t += 500;
        int gen;
        if (race)
        {
            t = Type(gate, Marker[..2], t); // typed before the focus event
            gen = gate.FocusChanged(t - 100);
            t = Type(gate, Marker[2..], t);
            gate.Classified(t, FocusClass.Password, gen);
        }
        else
        {
            gen = gate.FocusChanged(t);
            gate.Classified(t + 20, FocusClass.Password, gen);
            t = Type(gate, Marker, t + 50);
        }

        draft.Tick(t + DraftStore.IntervalMs, Snapshot);
        draft.WaitIdle();
        gen = gate.FocusChanged(t + 6000);
        gate.Classified(t + 6010, FocusClass.Normal, gen);
        t = Type(gate, "X", t + 6100);
        gate.Finish(t + 1000);
        recorder.Finish(t + 1000);

        var macro = Snapshot();
        var macroPath = _tmp.Sub("out.retask");
        AtomicFile.WriteMacro(macroPath, macro);
        draft.Tick(t + (3 * DraftStore.IntervalMs), Snapshot);
        draft.WaitIdle();
        var historyPath = new RecordingHistory(_tmp.Sub("history")).Add(macro, DateTime.Now);
        var report = new DiagnosticReport();
        report.Add("Recording", "Last state", "keyboard paused: " + gate.CurrentPause);
        var reportText = report.ToText(Redactor.ForCurrentUser());
        var errorText = ErrorReport.Build(new InvalidOperationException("test"), "0.1.0", "26300", DateTime.UtcNow, Redactor.ForCurrentUser());

        var downs = macro.Actions.OfType<KeyAction>().Where(k => k.Down).Select(k => k.Vk).ToList();
        Assert.Equal("OKX".Select(c => (int)c), downs);
        var marker = Marker.Select(c => (int)c).ToList();
        foreach (var file in new[] { macroPath, draft.FilePath, historyPath })
        {
            var reread = AtomicFile.ReadMacro(file).Actions.OfType<KeyAction>().Select(k => k.Vk).ToList();
            Assert.False(ContainsSequence(reread, marker), file);
            Assert.DoesNotContain(reread, vk => "CNRY".Contains((char)vk, StringComparison.Ordinal));
            Assert.DoesNotContain(Marker, Encoding.Latin1.GetString(File.ReadAllBytes(file)), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Marker, reportText, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, errorText, StringComparison.Ordinal);
    }
}
