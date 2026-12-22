using ReTasked.Core.Model;
using ReTasked.Core.Ports;

namespace ReTasked.Core.Playback;

/// <summary>The keys and buttons playback pressed and has not released yet. Every send goes through <see cref="Send"/>
/// and every exit path through <see cref="ReleaseAll"/>, which releases exactly these and restores modifiers the user physically holds.
/// Thread-safe: the exit and crash handlers may call ReleaseAll while the playback thread is sending.</summary>
public sealed class HeldInputSet
{
    public const int MaxBatch = 16;

    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];

    private readonly Lock _lock = new();
    private readonly Dictionary<long, InputEvent> _keys = [];
    private int _buttons;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _keys.Count + int.PopCount(_buttons);
            }
        }
    }

    /// <summary>Ctrl, Shift, Alt and Win that the playback holds now.</summary>
    public Safety.HotkeyModifiers HeldModifiers()
    {
        var m = Safety.HotkeyModifiers.None;
        lock (_lock)
        {
            foreach (var e in _keys.Values)
            {
                m |= e.Vk switch
                {
                    0x10 or 0xA0 or 0xA1 => Safety.HotkeyModifiers.Shift,
                    0x11 or 0xA2 or 0xA3 => Safety.HotkeyModifiers.Control,
                    0x12 or 0xA4 or 0xA5 => Safety.HotkeyModifiers.Alt,
                    0x5B or 0x5C => Safety.HotkeyModifiers.Win,
                    _ => Safety.HotkeyModifiers.None,
                };
            }
        }

        return m;
    }

    public bool IsHeld(InputEvent e)
    {
        lock (_lock)
        {
            return IsHeldUnlocked(e);
        }
    }

    /// <summary>Sends up to <see cref="MaxBatch"/> events as one call and tracks what was accepted.
    /// Once <paramref name="stop"/> is set only releases are allowed. A release of something we do not hold is never sent
    /// (it would release a key the user holds). Returns false when the sink accepted fewer events than given.</summary>
    public bool Send(IInputSink sink, ReadOnlySpan<InputEvent> events, StopFlag stop)
    {
        if (events.Length > MaxBatch)
        {
            throw new ArgumentException("At most 16 events per call.", nameof(events));
        }

        Span<InputEvent> buffer = stackalloc InputEvent[MaxBatch];
        lock (_lock)
        {
            var n = 0;
            foreach (var e in events)
            {
                if (!e.IsRelease && stop.IsSet)
                {
                    continue;
                }

                if (e.IsRelease && !IsHeldAfter(buffer[..n], e))
                {
                    continue;
                }

                buffer[n++] = e;
            }

            if (n == 0)
            {
                return true;
            }

            var accepted = sink.Send(buffer[..n]);
            for (var i = 0; i < accepted && i < n; i++)
            {
                Apply(buffer[i]);
            }

            return accepted >= n;
        }
    }

    /// <summary>The single exit path: releases every key and button we pressed, in batches of at most 16, and in the LAST call
    /// presses again the modifiers the user physically holds. Never throws; afterwards the set holds only releases Windows refused.</summary>
    public int ReleaseAll(IInputSink sink, IPhysicalKeyState physical)
    {
        lock (_lock)
        {
            var events = new List<InputEvent>(_keys.Count + 5);
            var restore = new List<InputEvent>();
            foreach (var key in _keys.Values)
            {
                events.Add(key with { Down = false });
                if (Array.IndexOf(Modifiers, key.Vk) >= 0 && SafeIsDown(physical, key.Vk))
                {
                    restore.Add(key with { Down = true });
                }
            }

            foreach (var b in Enum.GetValues<MouseButton>())
            {
                if ((_buttons & ButtonBit(b)) != 0)
                {
                    events.Add(InputEvent.MouseButton(b, false));
                }
            }

            var released = events.Count;
            events.AddRange(restore);
            _keys.Clear();
            _buttons = 0;
            for (var i = 0; i < events.Count; i += MaxBatch)
            {
                var batch = events.GetRange(i, Math.Min(MaxBatch, events.Count - i)).ToArray();
                int accepted;
                try
                {
                    accepted = sink.Send(batch);
                }
                catch (Exception)
                {
                    // The exit path never throws: after a failing batch each event is tried on its own.
                    accepted = 0;
                    foreach (var e in batch)
                    {
                        if (!TrySendOne(sink, e))
                        {
                            KeepIfRelease(e);
                        }
                    }

                    continue;
                }

                for (var j = Math.Max(accepted, 0); j < batch.Length; j++)
                {
                    KeepIfRelease(batch[j]);
                }
            }

            return released;
        }
    }

    private static bool TrySendOne(IInputSink sink, InputEvent e)
    {
        try
        {
            return sink.Send([e]) == 1;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>A release Windows did not accept (UIPI) stays in the set, so a later ReleaseAll can retry it.</summary>
    private void KeepIfRelease(InputEvent e)
    {
        if (e.IsRelease)
        {
            Apply(e with { Down = true });
        }
    }

    private static bool SafeIsDown(IPhysicalKeyState physical, int vk)
    {
        try
        {
            return physical.IsPhysicallyDown(vk);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static long KeyId(InputEvent e) => (e.Vk & 0xFF) + ((long)(e.Scan & 0xFFFF) << 8) + (e.Extended ? 1L << 24 : 0) + (e.Kind == InputKind.Unicode ? 1L << 25 : 0);

    private static int ButtonBit(MouseButton b) => 1 << (int)b;

    private bool IsHeldUnlocked(InputEvent e) =>
        e.Kind is InputKind.Key or InputKind.Unicode ? _keys.ContainsKey(KeyId(e)) : (_buttons & ButtonBit(e.Button)) != 0;

    /// <summary>Held once the events before it in the same call are sent (typed text presses and releases in one call).</summary>
    private bool IsHeldAfter(ReadOnlySpan<InputEvent> before, InputEvent e)
    {
        for (var i = before.Length - 1; i >= 0; i--)
        {
            if (before[i] == e with { Down = before[i].Down })
            {
                return before[i].Down;
            }
        }

        return IsHeldUnlocked(e);
    }

    private void Apply(InputEvent e)
    {
        switch (e.Kind)
        {
            case InputKind.Key or InputKind.Unicode when e.Down:
                _keys[KeyId(e)] = e;
                break;
            case InputKind.Key or InputKind.Unicode:
                _keys.Remove(KeyId(e));
                break;
            case InputKind.Button when e.Down:
                _buttons |= ButtonBit(e.Button);
                break;
            case InputKind.Button:
                _buttons &= ~ButtonBit(e.Button);
                break;
        }
    }
}
