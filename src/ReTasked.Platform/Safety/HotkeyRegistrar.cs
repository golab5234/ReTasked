using System.Runtime.InteropServices;
using ReTasked.Core.Safety;
using ReTasked.Platform.Native;
using ReTasked.Platform.Shell;

namespace ReTasked.Platform.Safety;

/// <summary>One RegisterHotKey result.</summary>
public sealed record HotkeyRegistration(HotkeyCommand Command, Hotkey Key, bool Registered, int Error, string? ProbableUser);

/// <summary>The RegisterHotKey layer: its own thread and hidden top-level window, MOD_NOREPEAT, UnregisterHotKey always
/// before RegisterHotKey (registering the same id again ADDS a second hotkey), registered again after an Explorer restart
/// (TaskbarCreated), resume from sleep and a session change. A failure is a warning with a hint, never an error: for F12 this layer is
/// only the second one behind the hook and the key-state poller.</summary>
public sealed class HotkeyRegistrar() : MessageWindowThread("ReTasked hotkeys")
{
    private readonly Dictionary<int, (HotkeyCommand Command, Hotkey Key)> _wanted = [];
    private readonly HashSet<int> _active = [];
    private int _reRegistrations;

    /// <summary>Raised on the registrar thread when a registered hotkey is pressed.</summary>
    public event Action<HotkeyCommand>? Pressed;

    public IReadOnlyList<HotkeyRegistration> Results { get; private set; } = [];

    public int ReRegistrations => Volatile.Read(ref _reRegistrations);

    /// <summary>Replaces all hotkeys. Returns one result per assigned command.</summary>
    public IReadOnlyList<HotkeyRegistration> Apply(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Hwnd == 0)
        {
            return Results; // not started (or failed to start): nothing to register; the hook still handles every shortcut
        }

        Invoke(
            () =>
            {
                _wanted.Clear();
                foreach (var (command, key) in settings.Assigned())
                {
                    _wanted[(int)command + 1] = (command, key);
                }

                RegisterAll();
            },
            TimeSpan.FromSeconds(5));
        return Results;
    }

    /// <summary>Simulates WM_HOTKEY for a command (the stop path of the emergency-stop test).</summary>
    public void SimulatePress(HotkeyCommand command) => User32.PostMessageW(Hwnd, User32.WmHotkey, (int)command + 1, 0);

    protected override void OnCreated() => WtsApi32.WTSRegisterSessionNotification(Hwnd, WtsApi32.NotifyForThisSession);

    protected override void OnClosing()
    {
        UnregisterAll();
        WtsApi32.WTSUnRegisterSessionNotification(Hwnd);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == User32.WmHotkey)
        {
            if (_wanted.TryGetValue((int)wParam, out var w))
            {
                Pressed?.Invoke(w.Command);
            }

            return 0;
        }

        if (msg == NotifyIcon.TaskbarCreatedMessage
            || msg == User32.WmWtsSessionChange
            || (msg == User32.WmPowerBroadcast && wParam == User32.PbtApmResumeAutomatic))
        {
            Interlocked.Increment(ref _reRegistrations);
            RegisterAll();
            return msg == User32.WmPowerBroadcast ? 1 : 0;
        }

        return null;
    }

    private static uint Modifiers(HotkeyModifiers m) =>
        User32.ModNoRepeat
        | (m.HasFlag(HotkeyModifiers.Alt) ? 1u : 0)
        | (m.HasFlag(HotkeyModifiers.Control) ? 2u : 0)
        | (m.HasFlag(HotkeyModifiers.Shift) ? 4u : 0);

    private void UnregisterAll()
    {
        foreach (var id in _active)
        {
            User32.UnregisterHotKey(Hwnd, id);
        }

        _active.Clear();
    }

    private void RegisterAll()
    {
        UnregisterAll();
        var results = new List<HotkeyRegistration>();
        foreach (var (id, (command, key)) in _wanted)
        {
            // Win combinations belong to Windows: never registered.
            var ok = !key.Modifiers.HasFlag(HotkeyModifiers.Win) && User32.RegisterHotKey(Hwnd, id, Modifiers(key.Modifiers), (uint)key.Vk);
            var error = ok ? 0 : Marshal.GetLastPInvokeError();
            if (ok)
            {
                _active.Add(id);
            }

            results.Add(new HotkeyRegistration(command, key, ok, error, ok ? null : HotkeyRules.ProbableUser(key)));
        }

        Results = results;
    }
}
