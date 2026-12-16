using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>Small public views of user32 state for the app layer.</summary>
public static class KeyState
{
    /// <summary>GetAsyncKeyState: the emergency-stop poll between playback events.</summary>
    public static bool IsDown(int vk) => (User32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public static nint ForegroundWindow() => User32.GetForegroundWindow();
}