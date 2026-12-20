using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>Small public views of user32 state for the app layer.</summary>
public static class KeyState
{
    /// <summary>GetAsyncKeyState: the emergency-stop poll between playback events.</summary>
    public static bool IsDown(int vk) => (User32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public static nint ForegroundWindow() => User32.GetForegroundWindow();

    /// <summary>dwExtraInfo of the input message being handled now (only meaningful inside a mouse or key message handler).</summary>
    public static ulong CurrentMessageExtraInfo() => (ulong)User32.GetMessageExtraInfo();
}