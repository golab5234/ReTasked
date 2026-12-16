using System.Diagnostics;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Core.Safety;
using ReTasked.Platform.Input;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Safety;
using ReTasked.Platform.Timing;

namespace ReTasked.Input;

public enum SessionMode
{
    Idle,
    Recording,
    Playing,
    Paused,
}

/// <summary>Wires the input backends into record and play: the hook thread (keys, Desktop mouse, hotkeys, emergency stop), Raw Input
/// (Game-mode deltas, hook guard), RegisterHotKey, the safety poller, the session guard, the playback thread and the single exit path.
/// Events are raised on background threads; the UI marshals them.</summary>
public sealed class MacroSession : IDisposable
{
    private const long DebounceMs = 300;
    private readonly HookThread _hooks;
    private readonly RawInputReceiver _raw = new();
    private readonly HotkeyRegistrar _hotkeys = new();
    private readonly SessionGuard _session = new();
    private readonly SafetyPoller _poller = new();
    private readonly InputSignature _signature = InputSignature.NewSession();
    private readonly SendInputSink _sink;
    private readonly HeldInputSet _held = new();
    private readonly StopFlag _stop = new();
    private readonly HookEventFilter _filter;
    private readonly KeepAwake _keepAwake = new();
    private readonly ExitGuard _exitGuard;
    private readonly Lock _gate = new();
    private readonly long[] _lastCommand = new long[3];
    private HookGuard? _hookGuard;
    private Recorder? _recorder;
    private Thread? _player;
    private HotkeySettings _settings = HotkeySettings.Default;

    public MacroSession(HookThread hooks)
    {
        _hooks = hooks;
        _sink = new SendInputSink(_signature);
        _filter = new HookEventFilter(_signature) { OwnHotkeyVks = _settings.Vks };
        _exitGuard = ExitGuard.Install(_held, _sink, _filter, _stop);
    }

    /// <summary>(mode, localisation key or null, argument) on any thread.</summary>
    public event Action<SessionMode, string?, string?>? Changed;

    public SessionMode Mode { get; private set; }

    public Macro? LastMacro { get; private set; }

    public IReadOnlyList<HotkeyRegistration> HotkeyResults => _hotkeys.Results;

    /// <summary>Starts the receivers and registers the hotkeys. Returns false when a required layer could not start.</summary>
    public bool Start()
    {
        _hooks.Handler = OnHook;
        var rawOk = _raw.Start(TimeSpan.FromSeconds(2));
        _raw.MouseReport = OnRaw;
        var hotkeysOk = _hotkeys.Start(TimeSpan.FromSeconds(2));
        _hotkeys.Pressed += Command;
        if (hotkeysOk)
        {
            _hotkeys.Apply(_settings);
        }

        _poller.Session = _session;
        _poller.StopVk = _settings.EmergencyStop?.Vk ?? 0;
        _poller.CornerEnabled = _settings.EffectiveCornerFailsafe;
        _poller.Start();
        _hookGuard = new HookGuard(_hooks, _raw, _session);
        _hookGuard.Start();
        return rawOk && hotkeysOk;
    }

    /// <summary>UI thread heartbeat for the watchdog.</summary>
    public void Heartbeat() => _poller.Heartbeat();

    public void ToggleRecord()
    {
        lock (_gate)
        {
            if (Mode == SessionMode.Recording)
            {
                StopRecording();
            }
            else if (Mode == SessionMode.Idle)
            {
                var layout = Win32MonitorSource.Current();
                _recorder = new Recorder(Stopwatch.Frequency, Stopwatch.GetTimestamp(), layout, CursorProbe.AutoMode());
                SetMode(SessionMode.Recording, _recorder.Mode == MouseRecordMode.Game ? "State.RecordingGame" : "State.Recording");
            }
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (Mode != SessionMode.Idle)
            {
                return;
            }

            if (LastMacro is not { Actions.Count: > 0 } macro)
            {
                Changed?.Invoke(Mode, "State.NothingToPlay", null);
                return;
            }

            _stop.Reset();
            _session.TargetWindow = KeyState.ForegroundWindow();
            var layout = Win32MonitorSource.Current();
            _poller.Monitors = layout.Monitors.Select(m => m.Bounds).ToList();
            SetMode(SessionMode.Playing, "State.Playing");
            _player = new Thread(() => RunPlayback(macro, layout)) { IsBackground = true, Name = "ReTasked playback", Priority = ThreadPriority.Highest };
            _player.Start();
        }
    }

    /// <summary>Stop button, tray, F12: immediate stop of playback or end of recording.</summary>
    public void Stop(string reason)
    {
        _stop.Request(StopMode.Immediately, reason);
        lock (_gate)
        {
            if (Mode == SessionMode.Recording)
            {
                StopRecording();
            }
        }
    }

    public void Dispose()
    {
        _stop.Request(StopMode.Immediately, "Program exit");
        _player?.Join(TimeSpan.FromSeconds(2));
        _held.ReleaseAll(_sink, _filter);
        _hookGuard?.Dispose();
        _poller.Dispose();
        _hotkeys.Dispose();
        _raw.Dispose();
        _keepAwake.Dispose();
        _exitGuard.Dispose();
        _stop.Dispose();
    }

    private void StopRecording()
    {
        var recorder = _recorder!;
        recorder.Finish(Stopwatch.GetTimestamp());
        var macro = new Macro { Name = "Recording" };
        macro.Actions.AddRange(recorder.Actions);
        LastMacro = macro;
        _recorder = null;
        SetMode(SessionMode.Idle, "State.Recorded", macro.Actions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private void RunPlayback(Macro macro, MonitorLayout layout)
    {
        var warnings = PowerThrottling.Check();
        PowerThrottling.OptOut();
        _poller.Arm(_stop);
        PlaybackResult result;
        using (var waiter = new HighResWaiter(_stop))
        {
            var engine = new PlaybackEngine(QpcClock.Instance, waiter, _sink, _stop, _held, _filter, _keepAwake)
            {
                Pauses = _session,
                Paused = key => SetMode(SessionMode.Paused, key),
                Resumed = () => SetMode(SessionMode.Playing, "State.Playing"),
            };
            if (_settings.EmergencyStop is { } stopKey)
            {
                engine.StopKeyProbe = () => KeyState.IsDown(stopKey.Vk);
            }

            var vd = layout.VirtualDesktop;
            var translator = new ActionTranslator(
                t =>
                {
                    var p = CoordinateMapper.Map(t, layout);
                    return AbsoluteMapper.ToSendInput(p.X, p.Y, vd);
                },
                ActionTranslator.IsGameMode(macro.Actions));
            result = engine.Run(macro.Actions, translator, new PlaybackOptions { OwnHotkeyVks = _settings.Vks });
        }

        _poller.Disarm();
        PowerThrottling.Restore();
        lock (_gate)
        {
            var key = result.Outcome switch
            {
                PlaybackOutcome.Completed => "State.Done",
                PlaybackOutcome.Stopped => "State.Stopped",
                PlaybackOutcome.Blocked => "State.Blocked",
                PlaybackOutcome.LimitReached => "State.Limit",
                _ => "State.Failed",
            };
            SetMode(SessionMode.Idle, key, warnings.Count > 0 ? string.Join(" ", warnings) : result.Reason);
        }
    }

    private void SetMode(SessionMode mode, string? key, string? arg = null)
    {
        Mode = mode;
        Changed?.Invoke(mode, key, arg);
    }

    /// <summary>Consumer thread of the hook ring.</summary>
    private void OnHook(HookRecord r)
    {
        if (r.Kind == HookKind.Key && r.IsKeyDown && !r.IsInjected)
        {
            if (_settings.EmergencyStop is { } s && r.Vk == s.Vk)
            {
                Stop("Emergency stop key");
            }
            else if (_settings.Record is { } rec && r.Vk == rec.Vk)
            {
                Command(HotkeyCommand.Record);
            }
            else if (_settings.Play is { } play && r.Vk == play.Vk)
            {
                Command(HotkeyCommand.Play);
            }
        }

        var verdict = _filter.Classify(r);
        if (verdict == FilterVerdict.Record)
        {
            lock (_gate)
            {
                _recorder?.AddHook(r);
            }
        }
    }

    private void OnRaw(RawMouseReport r)
    {
        if (r.ExtraInfo == _signature.Nonce)
        {
            return; // our own playback
        }

        lock (_gate)
        {
            _recorder?.AddRaw(r.Qpc, r.X, r.Y, r.Absolute, r.VirtualDesktop);
        }
    }

    /// <summary>The hook and RegisterHotKey both report a press; the second report within 300 ms is the same press.</summary>
    private void Command(HotkeyCommand command)
    {
        var now = Environment.TickCount64;
        var i = (int)command;
        if (now - Interlocked.Read(ref _lastCommand[i]) < DebounceMs)
        {
            return;
        }

        Interlocked.Exchange(ref _lastCommand[i], now);
        switch (command)
        {
            case HotkeyCommand.Record:
                ToggleRecord();
                break;
            case HotkeyCommand.Play:
                Play();
                break;
            default:
                Stop("Emergency stop key");
                break;
        }
    }
}
