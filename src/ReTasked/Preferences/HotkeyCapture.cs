using System.Windows.Input;
using System.Windows.Interop;
using ReTasked.Core.Safety;

namespace ReTasked.Preferences;

/// <summary>Takes one typed shortcut: every key message goes here while it runs (F10 and Alt open no menu), the global shortcuts are
/// paused and always come back. Esc cancels, Delete or Backspace without modifiers means "no shortcut".</summary>
public sealed class HotkeyCapture
{
    private const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;
    private Action<bool>? _suspend;
    private Action<Hotkey?>? _typed;
    private Action? _ended;

    public bool Active => _suspend is not null;

    /// <param name="suspend">Pauses (true) and restores (false) every global shortcut.</param>
    /// <param name="typed">The shortcut, or null for "no shortcut"; called after the capture ended.</param>
    /// <param name="ended">Called whenever the capture ends, also without a shortcut.</param>
    public void Start(Action<bool> suspend, Action<Hotkey?> typed, Action ended)
    {
        ArgumentNullException.ThrowIfNull(suspend);
        End();
        _suspend = suspend;
        _typed = typed;
        _ended = ended;
        suspend(true);
        ComponentDispatcher.ThreadFilterMessage += OnMessage;
    }

    public void End()
    {
        if (_suspend is not { } suspend)
        {
            return;
        }

        _suspend = null;
        _typed = null;
        ComponentDispatcher.ThreadFilterMessage -= OnMessage;
        suspend(false);
        var ended = _ended;
        _ended = null;
        ended?.Invoke();
    }

    private void OnMessage(ref MSG msg, ref bool handled)
    {
        if (!Active || msg.message is not (WmKeyDown or WmSysKeyDown or WmKeyUp or WmSysKeyUp))
        {
            return;
        }

        handled = true; // nothing typed while capturing reaches a control or a menu
        if (msg.message is WmKeyUp or WmSysKeyUp)
        {
            return;
        }

        var vk = (int)msg.wParam & 0xFF;
        var mods = Modifiers();
        if (vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0xE5)
        {
            return; // wait for the key that goes with the modifiers
        }

        if (vk == 0x1B && mods == HotkeyModifiers.None)
        {
            End();
            return;
        }

        Hotkey? key = vk is 0x2E or 0x08 && mods == HotkeyModifiers.None ? null : new Hotkey(vk, mods);
        var typed = _typed;
        End();
        typed?.Invoke(key);
    }

    private static HotkeyModifiers Modifiers()
    {
        var m = HotkeyModifiers.None;
        var k = Keyboard.Modifiers;
        if (k.HasFlag(ModifierKeys.Control))
        {
            m |= HotkeyModifiers.Control;
        }

        if (k.HasFlag(ModifierKeys.Alt))
        {
            m |= HotkeyModifiers.Alt;
        }

        if (k.HasFlag(ModifierKeys.Shift))
        {
            m |= HotkeyModifiers.Shift;
        }

        if (k.HasFlag(ModifierKeys.Windows) || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            m |= HotkeyModifiers.Win;
        }

        return m;
    }
}
