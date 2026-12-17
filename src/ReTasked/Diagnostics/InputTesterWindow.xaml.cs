using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Core.Recording;
using ReTasked.Input;
using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;

namespace ReTasked.Diagnostics;

/// <summary>Shows what actually arrives: low-level hook messages with their injected flags and our playback signature, and Raw
/// Input reports. Display only: nothing is written to a file, a log or the diagnostic report.</summary>
public partial class InputTesterWindow : Window
{
    private const int MaxLines = 300;
    private readonly MacroSession _session;
    private readonly InputSignature _signature;
    private readonly ConcurrentQueue<string> _incoming = new();
    private readonly ObservableCollection<string> _lines = [];
    private readonly DispatcherTimer _flush;

    public InputTesterWindow(MacroSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        InitializeComponent();
        // It lists key names live (also what is typed into other windows): never part of a screen share or a recording.
        SourceInitialized += (_, _) => BarNative.ExcludeFromCapture(new WindowInteropHelper(this).Handle);
        _session = session;
        _signature = new InputSignature(session.SignatureNonce);
        Events.ItemsSource = _lines;
        _flush = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush(), Dispatcher);
        _session.HookTap += OnHook;
        _session.RawTap += OnRaw;
        _flush.Start();
        Closed += (_, _) =>
        {
            _flush.Stop();
            _session.HookTap -= OnHook;
            _session.RawTap -= OnRaw;
        };
    }

    public static string Describe(HookRecord r, InputSignature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        var who = !r.IsInjected ? "physical" : (r.Kind == HookKind.Key ? signature.MatchesKey(r.ExtraInfo) : signature.MatchesMouse(r.ExtraInfo)) ? "ReTasked playback" : "injected by another program";
        return r.Kind == HookKind.Key
            ? string.Create(CultureInfo.InvariantCulture, $"hook key   {MacroPreview.KeyName(r.Vk & 0xFF),-10} vk=0x{r.Vk:X2} scan=0x{r.Scan:X3} {(r.IsKeyDown ? "down" : "up")}  {who}")
            : string.Create(CultureInfo.InvariantCulture, $"hook mouse 0x{r.Message:X4} at ({r.X}, {r.Y}) data={r.MouseData}  {who}");
    }

    private void OnHook(HookRecord r) => _incoming.Enqueue(Describe(r, _signature));

    private void OnRaw(RawMouseReport r) => _incoming.Enqueue(string.Create(
        CultureInfo.InvariantCulture,
        $"raw mouse  {(r.Absolute ? "absolute" : "relative")} {r.X}, {r.Y} buttons=0x{r.ButtonFlags:X} {(r.ExtraInfo == _signature.Nonce ? "ReTasked playback" : "device or other program")}"));

    private void Flush()
    {
        while (_incoming.TryDequeue(out var line))
        {
            _lines.Add(line);
        }

        while (_lines.Count > MaxLines)
        {
            _lines.RemoveAt(0);
        }

        if (_lines.Count > 0)
        {
            Events.ScrollIntoView(_lines[^1]);
        }
    }

    private void OnClear(object sender, RoutedEventArgs e) => _lines.Clear();
}
