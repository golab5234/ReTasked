namespace ReTasked.Core.Recording;

/// <summary>What the accessibility layer says about the element that has keyboard focus.</summary>
public enum FocusClass
{
    Normal,
    Password,

    /// <summary>No answer (hung window, timeout, no accessibility service): treated like a password field (fail-closed).</summary>
    Unknown,
}

/// <summary>Why keys are not recorded right now; None = keys are recorded.</summary>
public enum KeyboardPause
{
    None,
    PasswordField,
    NoAnswer,
    UserPaused,
    ClicksOnly,
}

/// <summary>Fail-closed privacy filter between the hook consumer and the <see cref="Recorder"/>. Every event waits in a pending
/// buffer for at least <see cref="HoldTicks"/> and for as long as the focus classification is pending; when the classification
/// turns out to be a password field (or no answer comes in time) the buffered keys from around the focus change are discarded.
/// Key releases are kept only for presses that were kept, so a macro never ends with a key held down. Clicks-only mode and
/// the user's pause drop keys (clicks-only also drops moves). Nothing here is logged; discarded keys exist only in memory.</summary>
public sealed class PrivacyGate
{
    private readonly long _frequency;
    private readonly long _startQpc;
    private readonly List<Item> _buffer = [];
    private readonly HashSet<int> _keptDown = [];
    private readonly HashSet<int> _droppedDown = [];
    private FocusClass _class = FocusClass.Unknown;
    private bool _pending;
    private int _generation;
    private long _pendingSince;
    private KeyboardPause _reported = KeyboardPause.None;

    /// <param name="frequency">Ticks per second of the timestamps (QPC).</param>
    /// <param name="startQpc">Recording start: the focus classification starts pending.</param>
    /// <param name="firstGeneration">The first focus generation. A recording after another starts past the earlier gate's last
    /// generation, so that a slow answer meant for the earlier recording can never be taken for this one.</param>
    public PrivacyGate(long frequency, long startQpc, int firstGeneration = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        _frequency = frequency;
        _startQpc = startQpc;
        HoldTicks = frequency * 150 / 1000;
        AnswerTimeoutTicks = frequency;
        _generation = Math.Max(1, firstGeneration) - 1;
        FocusChanged(startQpc);
    }

    /// <summary>The current focus generation (the one an answer must carry to count).</summary>
    public int Generation => _generation;

    /// <summary>Committed hook records, in order.</summary>
    public Action<HookRecord>? HookOut { get; set; }

    /// <summary>Committed Raw Input reports (qpc, x, y, absolute, virtual desktop), in order.</summary>
    public Action<long, int, int, bool, bool>? RawOut { get; set; }

    /// <summary>Raised when the reason for not recording keys changes (None = recording keys again).</summary>
    public Action<KeyboardPause>? PauseChanged { get; set; }

    public Action<int>? RequestFocusCheck { get; set; }

    private bool _clicked;

    public long HoldTicks { get; init; }

    public long AnswerTimeoutTicks { get; init; }

    public bool UserPaused { get; private set; }

    public bool ClicksOnly { get; set; }

    public FocusClass Focus => _class;

    public bool IsPending => _pending;

    public int Buffered => _buffer.Count;

    public KeyboardPause CurrentPause =>
        ClicksOnly ? KeyboardPause.ClicksOnly
        : UserPaused ? KeyboardPause.UserPaused
        : _pending ? KeyboardPause.None
        : _class switch
        {
            FocusClass.Password => KeyboardPause.PasswordField,
            FocusClass.Unknown => KeyboardPause.NoAnswer,
            _ => KeyboardPause.None,
        };

    /// <summary>The focused element changed (UIA FocusChanged arrived, or the foreground window changed): classification pending.</summary>
    /// <returns>The generation to pass back to <see cref="Classified"/>.</returns>
    public int FocusChanged(long qpc)
    {
        if (!_pending)
        {
            _pending = true;
            _pendingSince = qpc;
        }

        return ++_generation;
    }

    /// <summary>The classification of the element focused at <paramref name="generation"/>. A stale Normal answer (focus moved
    /// again since) is ignored; a stale Password or Unknown answer still discards the buffered keys.</summary>
    public void Classified(long qpc, FocusClass focus, int generation)
    {
        if (generation != _generation)
        {
            if (focus != FocusClass.Normal && _pending)
            {
                Discard(_pendingSince - HoldTicks);
            }

            return;
        }

        Classified(qpc, focus);
    }

    private void Classified(long qpc, FocusClass focus)
    {
        if (!_pending)
        {
            _class = focus;
            Report();
            return;
        }

        _pending = false;
        _class = focus;
        if (focus != FocusClass.Normal)
        {
            Discard(_pendingSince - HoldTicks);
        }

        Pump(qpc);
        Report();
    }

    public void ToggleUserPause(long qpc)
    {
        UserPaused = !UserPaused;
        Pump(qpc);
        Report();
    }

    public void AddHook(HookRecord r, long nowQpc)
    {
        if (r.Qpc < _startQpc)
        {
            // Typed before the start (for example into the pre-recording question while the hook consumer waited for it).
            if (r.Kind == HookKind.Key)
            {
                Drop(r.Vk, r.IsKeyDown);
            }

            Pump(nowQpc);
            return;
        }

        if (r.Kind == HookKind.Mouse && r.Message is HookRecord.WmLButtonDown or HookRecord.WmRButtonDown or HookRecord.WmMButtonDown)
        {
            _clicked = true;
        }

        if (r.Kind == HookKind.Key)
        {
            var down = r.IsKeyDown;
            // Focus notifications can arrive after the hold buffer has drained.
            if (_clicked && down && !ClicksOnly && !UserPaused)
            {
                _clicked = false;
                var generation = FocusChanged(nowQpc);
                RequestFocusCheck?.Invoke(generation);
            }
            var releaseOfKept = !down && IsKeptDown(r.Vk);
            if ((CurrentPause != KeyboardPause.None && !releaseOfKept) || (!down && !releaseOfKept && _droppedDown.Contains(r.Vk)))
            {
                Drop(r.Vk, down);
                Pump(nowQpc);
                return;
            }
        }
        else if (ClicksOnly && r.Message == HookRecord.WmMouseMove)
        {
            Pump(nowQpc);
            return;
        }

        Insert(new Item(r, default, IsRaw: false));
        Pump(nowQpc);
    }

    public void AddRaw(long qpc, int x, int y, bool absolute, bool virtualDesktop, long nowQpc)
    {
        if (!ClicksOnly && qpc >= _startQpc)
        {
            Insert(new Item(default, new Raw(qpc, x, y, absolute, virtualDesktop), IsRaw: true));
        }

        Pump(nowQpc);
    }

    /// <summary>Commits what is old enough; resolves an unanswered classification as <see cref="FocusClass.Unknown"/>.</summary>
    public void Pump(long nowQpc)
    {
        if (_pending && nowQpc - _pendingSince >= AnswerTimeoutTicks)
        {
            Classified(nowQpc, FocusClass.Unknown);
            return;
        }

        var limit = _pending ? Math.Min(_pendingSince - HoldTicks, nowQpc - HoldTicks) : nowQpc - HoldTicks;
        Commit(limit);
    }

    /// <summary>End of recording: an unresolved classification is discarded (fail-closed), the rest is committed.</summary>
    public void Finish(long nowQpc)
    {
        if (_pending)
        {
            _pending = false;
            _class = FocusClass.Unknown;
            Discard(_pendingSince - HoldTicks);
        }

        Commit(long.MaxValue);
    }

    /// <summary>Hook records and raw reports are stamped on different threads and may arrive out of order: keep the buffer in time order.</summary>
    private void Insert(Item item)
    {
        var i = _buffer.Count;
        while (i > 0 && Time(_buffer[i - 1]) > Time(item))
        {
            i--;
        }

        _buffer.Insert(i, item);
    }

    private static long Time(Item i) => i.IsRaw ? i.RawReport.Qpc : i.Hook.Qpc;

    private bool IsKeptDown(int vk) => _keptDown.Contains(vk) || _buffer.Exists(i => !i.IsRaw && i.Hook.Kind == HookKind.Key && i.Hook.Vk == vk && i.Hook.IsKeyDown);

    private void Drop(int vk, bool down)
    {
        if (down)
        {
            _droppedDown.Add(vk);
        }
        else
        {
            _droppedDown.Remove(vk);
        }
    }

    private void Discard(long fromQpc)
    {
        var kept = new List<Item>(_buffer.Count);
        var down = new HashSet<int>(_keptDown);
        foreach (var item in _buffer)
        {
            if (item.IsRaw || item.Hook.Kind != HookKind.Key || Time(item) < fromQpc)
            {
                Track(down, item);
                kept.Add(item);
                continue;
            }

            var isDown = item.Hook.IsKeyDown;
            if (!isDown && down.Contains(item.Hook.Vk))
            {
                Track(down, item);
                kept.Add(item);
            }
            else
            {
                Drop(item.Hook.Vk, isDown);
            }
        }

        _buffer.Clear();
        _buffer.AddRange(kept);
    }

    private static void Track(HashSet<int> down, Item item)
    {
        if (item.IsRaw || item.Hook.Kind != HookKind.Key)
        {
            return;
        }

        if (item.Hook.IsKeyDown)
        {
            down.Add(item.Hook.Vk);
        }
        else
        {
            down.Remove(item.Hook.Vk);
        }
    }

    private void Commit(long limitQpc)
    {
        var n = 0;
        while (n < _buffer.Count && Time(_buffer[n]) <= limitQpc)
        {
            var item = _buffer[n];
            if (item.IsRaw)
            {
                RawOut?.Invoke(item.RawReport.Qpc, item.RawReport.X, item.RawReport.Y, item.RawReport.Absolute, item.RawReport.VirtualDesktop);
            }
            else
            {
                Track(_keptDown, item);
                HookOut?.Invoke(item.Hook);
            }

            n++;
        }

        if (n > 0)
        {
            _buffer.RemoveRange(0, n);
        }
    }

    private void Report()
    {
        var now = CurrentPause;
        if (now != _reported)
        {
            _reported = now;
            PauseChanged?.Invoke(now);
        }
    }

    /// <summary>Milliseconds for tests and messages.</summary>
    public long TicksFromMs(long ms) => _frequency * ms / 1000;

    private readonly record struct Raw(long Qpc, int X, int Y, bool Absolute, bool VirtualDesktop);

    private readonly record struct Item(HookRecord Hook, Raw RawReport, bool IsRaw);
}
