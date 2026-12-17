using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Shows the real compact bar window and reads its window styles and display affinity from Windows.</summary>
public class BarWindowTests
{
    private const uint WsExToolWindow = 0x80;
    private const uint WsExNoActivate = 0x8000000;
    private const uint WsExTransparent = 0x20;
    private const uint WdaExcludeFromCapture = 0x11;

    [WpfFact]
    public void M1_020_Styles_applied()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Show();
        try
        {
            var hwnd = window.Handle;
            Assert.NotEqual(0, hwnd);
            var ex = BarNative.ExStyle(hwnd);
            Assert.True((ex & WsExToolWindow) != 0, "WS_EX_TOOLWINDOW missing (taskbar button, Alt+Tab)");
            Assert.True((ex & WsExNoActivate) != 0, "WS_EX_NOACTIVATE missing (the bar would take focus from a game)");
            Assert.True((ex & WsExTransparent) == 0, "the awake bar must not be click-through");
            Assert.True(window.ExcludedFromCapture);
            Assert.Equal(WdaExcludeFromCapture, BarNative.DisplayAffinity(hwnd));
            Assert.True(window.Topmost);
            Assert.False(window.ShowInTaskbar);
            Assert.NotEqual(hwnd, KeyState.ForegroundWindow());

            // Bar keyboard mode removes WS_EX_NOACTIVATE and puts it back.
            window.SetKeyboardMode(true);
            Assert.True((BarNative.ExStyle(hwnd) & WsExNoActivate) == 0);
            window.SetKeyboardMode(false);
            Assert.True((BarNative.ExStyle(hwnd) & WsExNoActivate) != 0);
        }
        finally
        {
            window.Close();
        }
    }
}
