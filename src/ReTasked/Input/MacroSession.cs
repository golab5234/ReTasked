using System.Diagnostics;
using System.IO;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Recording;
using ReTasked.Core.Ports;
using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using ReTasked.Platform.Input;
using ReTasked.Platform.Elevation;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Privacy;
using ReTasked.Platform.Safety;
using ReTasked.Platform.Screen;
using ReTasked.Platform.Shell;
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

    /// <summary>VK_PAUSE: pause and resume keyboard recording (never recorded itself).</summary>
    public const int PauseKeyboardVk = 0x13;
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
    private readonly FocusWatcher _focus = new();
    private readonly DraftStore? _draft;
    private readonly PlaybackCursor _cursorOwner = new();
    private readonly GdiPixelSource _pixels = new();
    private volatile MonitorLayout? _playLayout;
    private HookGuard? _hookGuard;
    private Recorder? _recorder;
    private PrivacyGate? _privacy;
    private int _nextFocusGeneration = 1;
    private HelperConnection? _helper;
    private bool _draftFailed;
    private readonly bool[] _keyHeld = new bool[256];
    private int _asking;
    private Thread? _player;
    private volatile HotkeySettings _settings = HotkeySettings.Default;
    private volatile bool _hotkeysSuspended;
    private volatile IReadOnlyList<Hotkey> _macroKeys = [];
    private int _stopRequests;

    public MacroSession(HookThread hooks, DraftStore? draft = null)
    {
        _hooks = hooks;
        _draft = draft;
        _sink = new SendInputSink(_signature);
        _filter = new HookEventFilter(_signature) { OwnHotkeyVks = OwnVks, OwnChords = OwnChords };
        _exitGuard = ExitGuard.Install(_held, _sink, _filter, _stop);
    }

    /// <summary>(mode, localisation key or null, argument) on any thread.</summary>
    public event Action<SessionMode, string?, string?>? Changed;

    public SessionMode Mode { get; private set; }

    public Macro? LastMacro { get; private set; }

    /// <summary>False for a macro opened from a file: the first playback needs the preview and the user's consent.</summary>
    public bool LastMacroTrusted { get; private set; } = true;

    /// <summary>Recording or keyboard-privacy mode: drop keys and moves.</summary>
    public bool ClicksOnly { get; set; }

    private bool _cornerStop = true;

    /// <summary>User option: stop on mouse in a corner. Forced on when the emergency-stop key is disabled.</summary>
    public bool CornerStop
    {
        get => _cornerStop;
        set
        {
            _cornerStop = value;
            ApplyCorner();
        }
    }

    private void ApplyCorner() => _poller.CornerEnabled = (_cornerStop && _settings.CornerFailsafe) || _settings.EmergencyStop is null;

    /// <summary>Playback iterations; 0 = until stopped.</summary>
    public int Loops { get; set; } = 1;

    public int SpeedPermille { get; set; } = 1000;

    /// <summary>Timing randomness in microseconds either way; 0 = off (the default).</summary>
    public int JitterUs { get; set; }

    /// <summary>Mouse mode of the next recording: null = Auto (Game when the cursor is hidden or confined).</summary>
    public MouseRecordMode? RecordMouseMode { get; set; }

    /// <summary>A window brought to the front when playback starts; 0 = the window in front at Play.</summary>
    public nint TargetWindow { get; set; }

    /// <summary>Record positions inside <see cref="TargetWindow"/> instead of screen positions.</summary>
    public bool RecordInWindow { get; set; }

    /// <summary>The windows of the desktop (tests use their own).</summary>
    internal IWindowSource Windows { get; init; } = new Win32WindowSource();

    public HotkeySettings Hotkeys => _settings;

    /// <summary>" (F10)" with the current Record shortcut, empty when it is off: for texts that name it.</summary>
    public string RecordHint => _settings.Record is { } r ? " (" + r + ")" : string.Empty;

    /// <summary>Replaces every shortcut at once: hook commands, RegisterHotKey, the stop-key poller and playback probe, the elevated helper,
    /// the recording and playback filters and the corner rule. Nothing keeps the old keys. Returns the RegisterHotKey results.</summary>
    public IReadOnlyList<HotkeyRegistration> ApplyHotkeys(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (HotkeyRules.Check(settings).Count > 0)
        {
            throw new ArgumentException("The shortcuts break the rules.", nameof(settings));
        }

        lock (_gate)
        {
            _settings = settings;
            _filter.OwnHotkeyVks = OwnVks;
            _filter.OwnChords = OwnChords;
            _poller.StopVk = settings.EmergencyStop?.Vk ?? 0;
            ApplyCorner();
        }

        if (_helper is { } helper && !helper.SetStopKey(settings.EmergencyStop?.Vk ?? 0))
        {
            DetachHelper(); // a helper that did not take the new stop key must not keep watching the old one
        }

        return _hotkeysSuspended ? _hotkeys.Results : _hotkeys.Apply(settings, _macroKeys);
    }

    /// <summary>Replaces the shortcuts of the library macros. They act only while nothing is recorded or played and, like the program's
    /// own shortcuts, are never recorded or replayed. Returns the RegisterHotKey results.</summary>
    public IReadOnlyList<MacroHotkeyRegistration> ApplyMacroHotkeys(IReadOnlyList<Hotkey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Distinct().Count() != keys.Count || HotkeyRules.MacroConflict(_settings, keys) is not null)
        {
            throw new ArgumentException("The macro shortcuts break the rules.", nameof(keys));
        }

        lock (_gate)
        {
            _macroKeys = [.. keys];
            _filter.OwnHotkeyVks = OwnVks;
            _filter.OwnChords = OwnChords;
        }

        if (!_hotkeysSuspended)
        {
            _hotkeys.Apply(_settings, _macroKeys);
        }

        return _hotkeys.MacroResults;
    }

    public IReadOnlyList<Hotkey> MacroHotkeys => _macroKeys;

    /// <summary>A macro shortcut was pressed while idle (registrar thread), with the ticket for <see cref="PlayLibrary"/>.</summary>
    public event Action<Hotkey, int>? MacroHotkeyPressed;

    /// <summary>Grows with every stop request: a stop pressed while a macro file is still being read cancels its start.</summary>
    public int StopTicket => Volatile.Read(ref _stopRequests);

    internal void OnMacroHotkey(Hotkey key)
    {
        if (CaptureShortcut is { } capture)
        {
            capture(key.Vk);
            return;
        }

        if (Mode == SessionMode.Idle && !_hotkeysSuspended)
        {
            MacroHotkeyPressed?.Invoke(key, StopTicket);
        }
    }

    /// <summary>Plays a library macro the user approved, with the playback options of the bar. The macro in memory is kept.
    /// False when it did not start: something is recorded or played, or Stop was pressed since <paramref name="ticket"/>.</summary>
    public bool PlayLibrary(Macro macro, int ticket)
    {
        lock (_gate)
        {
            if (Mode != SessionMode.Idle || ticket != StopTicket)
            {
                return false;
            }

            Play(macro, null, ticket);
            return Mode != SessionMode.Idle;
        }
    }

    /// <summary>While a shortcut is being typed in the settings: no shortcut acts (RegisterHotKey off, hook commands ignored) so the
    /// key reaches the window. Only while idle; the stop key still stops a recording or playback that starts meanwhile.</summary>
    public void SuspendHotkeys(bool suspend)
    {
        if (_hotkeysSuspended == suspend)
        {
            return;
        }

        _hotkeysSuspended = suspend;
        // The stop key stays registered: it is in no other shortcut, so typing a shortcut never needs it to reach the window.
        _hotkeys.Apply(suspend ? new HotkeySettings(null, null, _settings.EmergencyStop, Bar: []) : _settings, suspend ? [] : _macroKeys);
    }

    public bool HotkeysSuspended => _hotkeysSuspended;

    private Action<int>? _captureShortcut;
    public Action<int>? CaptureShortcut
    {
        get => Volatile.Read(ref _captureShortcut);
        set => Volatile.Write(ref _captureShortcut, value);
    }

    /// <summary>A bar command from its global hotkey (registrar thread); never raised while a macro plays.</summary>
    public event Action<HotkeyCommand>? BarCommand;

    public bool FocusClassifierAvailable => _focus.Available;

    public uint SignatureNonce => _signature.Nonce;

    public int StopVk => _settings.EmergencyStop?.Vk ?? 0;

    public bool HelperConnected => _helper is { IsAlive: true };

    /// <summary>A finished recording (on the consumer or UI thread).</summary>
    public event Action<Macro>? RecordingFinished;

    /// <summary>Play was pressed for an untrusted macro: show the preview (any thread).</summary>
    public event Action<Macro>? PreviewRequired;

    /// <summary>Every hook record and raw report as it arrives (Input Tester); never stored.</summary>
    public event Action<HookRecord>? HookTap;

    public event Action<RawMouseReport>? RawTap;

    /// <summary>For tests: the filter that keeps the program's own keys out of recordings.</summary>
    internal HookEventFilter Filter => _filter;

    private IReadOnlySet<int> OwnVks =>
        new HashSet<int>(_settings.Vks.Concat(_macroKeys.Where(k => k.Modifiers == HotkeyModifiers.None).Select(k => k.Vk))) { PauseKeyboardVk };

    private IReadOnlySet<Hotkey> OwnChords => new HashSet<Hotkey>(_settings.Chords.Concat(_macroKeys.Where(k => k.Modifiers != HotkeyModifiers.None)));

    private IInputSink ActiveSink => _helper is { IsAlive: true } h ? h : _sink;

    /// <summary>The macro to play next (a finished recording is trusted; an opened file is not until the preview is accepted).
    /// False while recording or playing: the macro is never replaced under a running session.</summary>
    public bool SetMacro(Macro macro, bool trusted)
    {
        lock (_gate)
        {
            if (Mode != SessionMode.Idle)
            {
                return false;
            }

            LastMacro = macro;
            LastMacroTrusted = trusted;
            return true;
        }
    }

    /// <summary>True while a mouse or key message of our own playback is being handled (a macro that clicks the program's own buttons).</summary>
    public bool HandlingOwnPlayback() => _signature.MatchesMouse(KeyState.CurrentMessageExtraInfo());

    /// <summary>The bar's record button: the click that stops a recording is not part of it.</summary>
    public void ToggleRecordFromWindow(PixelPoint cursor)
    {
        if (Mode == SessionMode.Recording)
        {
            ExcludeWindowClick(cursor);
        }

        ToggleRecord();
    }

    public bool TryApplyEdit(Macro original, Macro edited)
    {
        lock (_gate)
        {
            if (Mode != SessionMode.Idle || !ReferenceEquals(LastMacro, original))
            {
                return false;
            }

            LastMacro = edited;
            LastMacroTrusted = false;
            return true;
        }
    }

    /// <summary>The user accepted the preview of <paramref name="macro"/>: trusted only while it is still the macro to play (a second opened file replaces it and stays untrusted).</summary>
    public bool TrustMacro(Macro macro)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(LastMacro, macro))
            {
                return false;
            }

            LastMacroTrusted = true;
            return true;
        }
    }

    /// <summary>Diagnostics only: one relative mouse move with our signature; returns the SendInput call time in QPC ticks.</summary>
    public long InjectMoveForDiagnostics(int dx, int dy)
    {
        var t0 = Stopwatch.GetTimestamp();
        _sink.Send([InputEvent.MoveRelative(dx, dy)]);
        return Stopwatch.GetTimestamp() - t0;
    }

    /// <summary>Playback goes through the elevated helper while it is connected (elevated windows then do not pause playback).</summary>
    public void AttachHelper(HelperConnection helper)
    {
        ArgumentNullException.ThrowIfNull(helper);
        helper.StopKeyPressed += () => Stop("Emergency stop key (input helper)");
        _helper = helper;
        _session.ElevatedAllowed = true;
    }

    public void DetachHelper()
    {
        var h = _helper;
        _helper = null;
        _session.ElevatedAllowed = false;
        h?.Dispose();
    }

    public IReadOnlyList<HotkeyRegistration> HotkeyResults => _hotkeys.Results;

    /// <summary>Starts the receivers and registers the hotkeys. Returns false when a required layer could not start.</summary>
    public bool Start()
    {
        _hooks.Handler = OnHook;
        var rawOk = _raw.Start(TimeSpan.FromSeconds(2));
        _raw.MouseReport = OnRaw;
        var hotkeysOk = _hotkeys.Start(TimeSpan.FromSeconds(2));
        _hotkeys.Pressed += Command;
        _hotkeys.MacroPressed += OnMacroHotkey;
        if (hotkeysOk)
        {
            _hotkeys.Apply(_settings, _macroKeys);
        }

        _poller.Session = _session;
        _poller.CursorOwnedByPlayback = _cursorOwner.Owns;
        _poller.RefreshLayout = RefreshLayout;
        _filter.UserMovedMouse += _cursorOwner.HumanMoved;
        _poller.StopVk = _settings.EmergencyStop?.Vk ?? 0;
        ApplyCorner();
        _poller.WatchUi = true; // a UI thread that stops answering for 5 s stops the playback (the UI heartbeat is sent every second)
        _poller.Start();
        _hookGuard = new HookGuard(_hooks, _raw, _session);
        _hookGuard.Start();
        _focus.FocusMoved = () =>
        {
            lock (_gate)
            {
                return _privacy?.FocusChanged(Stopwatch.GetTimestamp()) ?? 0;
            }
        };
        _focus.Classified = (gen, c) =>
        {
            lock (_gate)
            {
                _privacy?.Classified(Stopwatch.GetTimestamp(), c, gen);
            }
        };
        _focus.Start(TimeSpan.FromSeconds(2)); // unavailable = keys are not recorded (fail-closed) and the UI says so
        return rawOk && hotkeysOk;
    }

    /// <summary>Reads the monitors again (display change message, or every half second during playback from the safety poller):
    /// playback maps to them, the corner rule and the recording use them.</summary>
    public void RefreshLayout()
    {
        MonitorLayout now;
        try
        {
            now = Win32MonitorSource.Current();
        }
        catch (ArgumentException)
        {
            return; // no monitor for a moment while the display changes: keep the last layout
        }

        if (_playLayout is { } play && !SameMonitors(play, now))
        {
            _playLayout = now;
            _poller.Monitors = now.Monitors.Select(m => m.Bounds).ToList();
        }

        lock (_gate)
        {
            if (_recorder is { } r && !SameMonitors(r.Layout, now))
            {
                r.Layout = now;
            }
        }
    }

    private static bool SameMonitors(MonitorLayout a, MonitorLayout b) => a.Monitors.SequenceEqual(b.Monitors);

    /// <summary>UI thread heartbeat for the watchdog.</summary>
    public void Heartbeat()
    {
        _poller.Heartbeat();
        if (_helper is { } h && !h.Ping())
        {
            DetachHelper();
            Changed?.Invoke(Mode, "Helper.Lost", null);
        }

        SaveDraft();
    }

    /// <summary>The working save: commits what the privacy gate released and writes it every 5 s while recording.</summary>
    private void SaveDraft()
    {
        Macro? snapshot = null;
        lock (_gate)
        {
            if (_recorder is null || _draft is null)
            {
                return;
            }

            _privacy?.Pump(Stopwatch.GetTimestamp());
            if (!_draftFailed)
            {
                snapshot = new Macro { Name = "Recording" };
                snapshot.Actions.AddRange(_recorder.Snapshot());
            }
        }

        if (snapshot is null)
        {
            return;
        }

        try
        {
            _draft.Tick(Environment.TickCount64, () => snapshot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _draftFailed = true;
            Changed?.Invoke(Mode, "Draft.Failed", null);
        }
    }

    /// <summary>Asked (on the calling thread, outside the lock) before a new recording starts; false cancels it.
    /// The app shows the unsaved-recording question and the first-recording warning here.</summary>
    public Func<bool>? BeforeRecording { get; set; }

    public void ToggleRecord()
    {
        if (Mode == SessionMode.Idle && BeforeRecording is { } ask)
        {
            if (Interlocked.Exchange(ref _asking, 1) == 1)
            {
                return; // a question is already open
            }

            try
            {
                if (!ask())
                {
                    return;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _asking, 0);
            }
        }

        lock (_gate)
        {
            if (Mode == SessionMode.Recording)
            {
                StopRecording();
            }
            else if (Mode == SessionMode.Idle)
            {
                var layout = Win32MonitorSource.Current();
                WindowRecorder? window = null;
                if (RecordInWindow && !TryStartWindow(layout, out window))
                {
                    return;
                }

                var start = Stopwatch.GetTimestamp();
                var recorder = new Recorder(Stopwatch.Frequency, start, layout, window is null ? RecordMouseMode ?? CursorProbe.AutoMode() : MouseRecordMode.Desktop) { Window = window };
                _recorder = recorder;
                _draftFailed = false;
                _draft?.Reset();
                recorder.ExcludeChord(start, _filter.PhysicalModifierKeys()); // the record shortcut's modifiers are released after the start
                _privacy = new PrivacyGate(Stopwatch.Frequency, start, _nextFocusGeneration)
                {
                    ClicksOnly = ClicksOnly,
                    RequestFocusCheck = _focus.Request,
                    HookOut = r => recorder.AddHook(r),
                    RawOut = recorder.AddRaw,
                    PauseChanged = p => Changed?.Invoke(SessionMode.Recording, PauseKey(p, recorder.Mode), null),
                };
                SetMode(SessionMode.Recording, PauseKey(_privacy.ClicksOnly ? KeyboardPause.ClicksOnly : KeyboardPause.None, recorder.Mode));
                _focus.Request(_privacy.Generation); // the gate starts pending
            }
        }
    }

    /// <summary>Recording inside a window needs a chosen window that exists and records positions, not game movement. False = told why.</summary>
    private bool TryStartWindow(MonitorLayout layout, out WindowRecorder? window)
    {
        window = null;
        var problem = TargetWindow == 0 ? "State.WindowPick"
            : RecordMouseMode == MouseRecordMode.Game ? "State.WindowNotGame"
            : !WindowList.BringToFront(TargetWindow) ? "State.TargetGone"
            : (window = WindowRecorder.Start(Windows, TargetWindow, layout)) is null ? "State.WindowUnusable"
            : null;
        if (problem is not null)
        {
            Changed?.Invoke(Mode, problem, null);
        }

        return problem is null;
    }

    public void Play() => Play(null, null);

    /// <summary>Plays a generated macro (the autoclicker) through the same engine and stop layers; the last recording is kept.</summary>
    public void PlayGenerated(Macro macro, int loops) => Play(macro, loops);

    private void Play(Macro? generated, int? loops, int? startTicket = null)
    {
        lock (_gate)
        {
            if (Mode != SessionMode.Idle)
            {
                return;
            }

            var ticket = startTicket ?? StopTicket;
            if ((generated ?? LastMacro) is not { Actions.Count: > 0 } macro)
            {
                Changed?.Invoke(Mode, "State.NothingToPlay", RecordHint);
                return;
            }

            // In Game mode a button presses where the cursor is: a button "inside a window" would skip every check of that window.
            if (ActionTranslator.IsGameMode(macro.Actions) && macro.Actions.Any(a => a is MouseMoveAction || WindowMapper.TargetOf(a)?.InWindow is not null))
            {
                Changed?.Invoke(Mode, "State.MixedMoves", null);
                return;
            }

            if (WindowMapper.HasUnknownWindow(macro.Actions))
            {
                Changed?.Invoke(Mode, "State.WindowUnknown", null);
                return;
            }

            var target = TargetWindow != 0 ? TargetWindow : KeyState.ForegroundWindow();
            WindowMapper? windows = null;
            if (WindowMapper.WindowsOf(macro.Actions) is { Count: > 0 } needed)
            {
                (windows, var problem, var name) = WindowMapper.Find(needed, TargetWindow, Windows);
                if (windows is null)
                {
                    Changed?.Invoke(Mode, problem, name);
                    return;
                }

                target = windows.First;
            }

            if (!SendInputSink.KeysMatchLayout(macro.Actions, target))
            {
                Changed?.Invoke(Mode, "State.KeyMismatch", null);
                return;
            }

            if (generated is null && !LastMacroTrusted)
            {
                PreviewRequired?.Invoke(macro);
                return;
            }

            _stop.Reset();
            if (StopTicket != ticket)
            {
                return; // Stop was pressed after the start was asked for (it counts before it sets the flag, so the reset cannot hide it)
            }

            if ((windows is not null || TargetWindow != 0) && !WindowList.BringToFront(target))
            {
                Changed?.Invoke(Mode, "State.TargetGone", null);
                return;
            }

            _session.TargetWindow = windows is null ? KeyState.ForegroundWindow() : target;
            var layout = Win32MonitorSource.Current();
            _playLayout = layout;
            _cursorOwner.Reset();
            _poller.Monitors = layout.Monitors.Select(m => m.Bounds).ToList();
            SetMode(SessionMode.Playing, "State.Playing");
            var options = new PlaybackOptions
            {
                OwnHotkeyVks = OwnVks,
                OwnChords = OwnChords,
                WaitForModifierRelease = true,
                Loops = loops ?? Loops,
                SpeedPermille = SpeedPermille,
                JitterUs = JitterUs,
            };
            _player = new Thread(() => RunPlayback(macro, layout, options, windows)) { IsBackground = true, Name = "ReTasked playback", Priority = ThreadPriority.Highest };
            _player.Start();
        }
    }

    /// <summary>Stop button, tray, F12: immediate stop of playback or end of recording.</summary>
    public void Stop(string reason)
    {
        Interlocked.Increment(ref _stopRequests);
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
        _held.ReleaseAll(ActiveSink, _filter);
        _helper?.ReleaseAll();
        DetachHelper();
        _focus.Dispose();
        _hookGuard?.Dispose();
        _poller.Dispose();
        _hotkeys.Dispose();
        _raw.Dispose();
        _keepAwake.Dispose();
        _exitGuard.Dispose();
        _stop.Dispose();
    }

    public void ExcludeWindowClick(PixelPoint point)
    {
        lock (_gate)
        {
            _recorder?.ExcludeClick(Stopwatch.GetTimestamp(), point);
        }
    }

    private void StopRecording()
    {
        var recorder = _recorder!;
        var now = Stopwatch.GetTimestamp();
        _privacy?.Finish(now);
        // A slow focus answer for this recording must never count for the next one.
        _nextFocusGeneration = (_privacy?.Generation ?? _nextFocusGeneration) + 1;
        recorder.Finish(now);
        recorder.ExcludeChord(now, _filter.PhysicalModifierKeys()); // a record shortcut with modifiers ended it
        var macro = new Macro { Name = "Recording" };
        macro.Actions.AddRange(recorder.Snapshot());
        LastMacro = macro;
        LastMacroTrusted = true;
        _recorder = null;
        _privacy = null;
        SetMode(SessionMode.Idle, "State.Recorded", macro.Actions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        RecordingFinished?.Invoke(macro);
    }

    private void RunPlayback(Macro macro, MonitorLayout layout, PlaybackOptions options, WindowMapper? windows)
    {
        var warnings = PowerThrottling.Check();
        PowerThrottling.OptOut();
        // Clear a previous helper stop only at the start of a new playback.
        if (_helper is { } helper && !helper.ReleaseAll())
        {
            _stop.Request(StopMode.Immediately, "Input helper unavailable");
        }

        _session.Refresh();
        _poller.Arm(_stop);
        PlaybackResult result;
        using (var waiter = new HighResWaiter(_stop))
        {
            // A minimised window needs a moment to come back (its corner is wrong until then), and any window to become the active one.
            for (var i = 0; windows is not null && i < 40 && !_stop.IsSet
                && (Windows.View(windows.First) is { Minimised: true } || (i < 10 && !Windows.InFront(windows.First))); i++)
            {
                Thread.Sleep(25);
            }

            var engine = new PlaybackEngine(QpcClock.Instance, waiter, ActiveSink, _stop, _held, _filter, _keepAwake)
            {
                Pauses = _session,
                Paused = key => SetMode(SessionMode.Paused, key),
                Resumed = () => SetMode(SessionMode.Playing, "State.Playing"),
                Pixels = _pixels,
                BeforeInput = windows is null ? null : windows.CheckInput,
                ResolvePixel = w => PixelMapper.Resolve(w, _playLayout ?? layout),
            };
            if (_settings.EmergencyStop is { } stopKey)
            {
                engine.StopKeyProbe = () => KeyState.IsDown(stopKey.Vk);
            }

            var translator = new ActionTranslator(
                a =>
                {
                    // The layout is read again when monitors change during playback (RefreshLayout).
                    var current = _playLayout ?? layout;
                    var at = WindowMapper.TargetOf(a)!;
                    var p = at.InWindow is null ? CoordinateMapper.Map(at, current) : windows!.Map(a, current);
                    _cursorOwner.Placed(p);
                    return AbsoluteMapper.ToSendInput(p.X, p.Y, current.VirtualDesktop);
                },
                ActionTranslator.IsGameMode(macro.Actions));
            result = engine.Run(macro.Actions, translator, options);
        }

        _poller.Disarm();
        _cursorOwner.Reset();
        PowerThrottling.Restore();
        lock (_gate)
        {
            var key = result.MessageKey ?? result.Outcome switch
            {
                PlaybackOutcome.Completed => "State.Done",
                PlaybackOutcome.Stopped => "State.Stopped",
                PlaybackOutcome.Blocked => "State.Blocked",
                PlaybackOutcome.LimitReached => "State.Limit",
                _ => "State.Failed",
            };
            SetMode(SessionMode.Idle, key, EndArgument(result, warnings));
        }
    }

    /// <summary>What the end message names. Power warnings only join the general messages: a message with its own key names a window.</summary>
    internal static string EndArgument(PlaybackResult result, IReadOnlyList<string> warnings) =>
        warnings.Count > 0 && result.MessageKey is null ? string.Join(" ", warnings) : result.Reason;

    private static string PauseKey(KeyboardPause pause, MouseRecordMode mode) => pause switch
    {
        KeyboardPause.PasswordField => "Privacy.PasswordField",
        KeyboardPause.NoAnswer => "Privacy.NoAnswer",
        KeyboardPause.UserPaused => "Privacy.UserPaused",
        KeyboardPause.ClicksOnly => "Privacy.ClicksOnly",
        _ => mode == MouseRecordMode.Game ? "State.RecordingGame" : "State.Recording",
    };

    private void SetMode(SessionMode mode, string? key, string? arg = null)
    {
        Mode = mode;
        Changed?.Invoke(mode, key, arg);
    }

    /// <summary>Consumer thread of the hook ring.</summary>
    internal void OnHook(HookRecord r)
    {
        HookTap?.Invoke(r);
        var repeat = false;
        if (r.Kind == HookKind.Key && !r.IsInjected)
        {
            // A held key repeats its key down: only the first press is a command (the stop key may repeat).
            var vk = r.Vk & 0xFF;
            repeat = r.IsKeyDown && _keyHeld[vk];
            _keyHeld[vk] = r.IsKeyDown;
        }

        var settings = _settings;
        var suspended = _hotkeysSuspended && Mode == SessionMode.Idle;
        if (r.Kind == HookKind.Key && r.IsKeyDown && !r.IsInjected && (!repeat || r.Vk == settings.EmergencyStop?.Vk) && !suspended)
        {
            if (r.Vk == PauseKeyboardVk)
            {
                lock (_gate)
                {
                    _privacy?.ToggleUserPause(Stopwatch.GetTimestamp());
                }
            }
            else if (settings.EmergencyStop is { } s && r.Vk == s.Vk)
            {
                Stop("Emergency stop key"); // whatever else is held: the stop key is in no other shortcut
            }
            else if (settings.Record is { } rec && r.Vk == rec.Vk && _filter.PhysicalModifiers() == rec.Modifiers)
            {
                Command(HotkeyCommand.Record);
            }
            else if (settings.Play is { } play && r.Vk == play.Vk && _filter.PhysicalModifiers() == play.Modifiers)
            {
                Command(HotkeyCommand.Play);
            }
        }

        var held = r.Kind == HookKind.Key && r.IsKeyDown ? _filter.PhysicalModifierKeys() : [];
        var verdict = _filter.Classify(r);
        if (verdict == FilterVerdict.Record)
        {
            lock (_gate)
            {
                if (r.Kind == HookKind.Mouse && _recorder is { Window: { } window } recorder)
                {
                    window.Observe(r.Qpc, recorder.Layout);
                }

                _privacy?.AddHook(r, Stopwatch.GetTimestamp());
            }
        }
        else if (verdict == FilterVerdict.OwnHotkey && held.Count > 0)
        {
            lock (_gate)
            {
                _recorder?.ExcludeChord(r.Qpc, held); // a shortcut with modifiers: its modifiers are not part of the recording
            }
        }
    }

    private void OnRaw(RawMouseReport r)
    {
        RawTap?.Invoke(r);
        if (r.ExtraInfo == _signature.Nonce)
        {
            return; // our own playback
        }

        if (r.X != 0 || r.Y != 0 || r.Absolute)
        {
            _cursorOwner.HumanMoved();
        }

        lock (_gate)
        {
            _privacy?.AddRaw(r.Qpc, r.X, r.Y, r.Absolute, r.VirtualDesktop, Stopwatch.GetTimestamp());
        }
    }

    /// <summary>The hook and RegisterHotKey both report a press; the second report within 300 ms is the same press.</summary>
    private void Command(HotkeyCommand command)
    {
        var capture = CaptureShortcut;
        if (capture is not null && _settings.KeyOf(command) is { } shortcut)
        {
            capture(shortcut.Vk);
            if (command > HotkeyCommand.EmergencyStop) { return; }
        }
        if (command > HotkeyCommand.EmergencyStop)
        {
            if (Mode is not (SessionMode.Playing or SessionMode.Paused))
            {
                BarCommand?.Invoke(command);
            }

            return;
        }

        var now = Environment.TickCount64;
        var i = (int)command;
        var previous = Interlocked.Read(ref _lastCommand[i]);
        if (now - previous < DebounceMs || Interlocked.CompareExchange(ref _lastCommand[i], now, previous) != previous)
        {
            return;
        }

        if (capture is not null && command != HotkeyCommand.EmergencyStop) { return; }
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
