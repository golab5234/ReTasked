using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ReTasked.Core.Bar;
using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Shows the real compact bar window and reads its window styles and display affinity from Windows.</summary>
public class BarWindowTests
{
    private const uint WsExToolWindow = 0x80;
    private const uint WsExAppWindow = 0x40000;
    private const uint WsExNoActivate = 0x8000000;
    private const uint WsExTransparent = 0x20;
    private const uint WdaExcludeFromCapture = 0x11;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_idle")]
    private static extern ref BarIdle Idle(MainWindow window);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Poll")]
    private static extern void Poll(MainWindow window);

    private static void SimulateIdle(MainWindow window)
    {
        // Keep the real pointer untouched and outside the bar for this single poll.
        var cursor = BarNative.Cursor();
        BarNative.MoveTo(window.Handle, cursor.X, cursor.Y + 100);
        Idle(window).Activity(Environment.TickCount64 - 6000);
        Poll(window);
    }

    [WpfFact]
    public async Task M2_019_Window_buttons_work_without_labels_and_restore_the_bar()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Bind(new Storage.AppSettings { BarLabels = false });
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var before = BarNative.WindowRect(window.Handle);
            var minimize = Assert.IsType<Button>(window.FindName("MinimizeButton"));
            var close = Assert.IsType<Button>(window.FindName("CloseButton"));
            Assert.True(minimize.IsVisible && close.IsVisible);
            Assert.Equal(ResizeMode.CanMinimize, window.ResizeMode);
            minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(WindowState.Minimized, window.WindowState);
            window.WindowState = WindowState.Normal;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(before, BarNative.WindowRect(window.Handle));
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            Assert.True(window.Topmost);
            Assert.Equal(WdaExcludeFromCapture, BarNative.DisplayAffinity(window.Handle));
            Assert.Equal(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
            bool closing = false;
            window.Closing += (_, e) => { e.Cancel = !closing; closing = true; };
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(closing && window.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [WpfFact]
    public async Task M1_021_Dialog_holds_the_bar_awake_then_restarts_idle()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            ComponentDispatcher.PushModal();
            try
            {
                SimulateIdle(window);
                Assert.Equal(BarLook.Awake, window.Visual.Look);
                Assert.Equal(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
            }
            finally
            {
                ComponentDispatcher.PopModal();
            }

            Poll(window);
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            SimulateIdle(window);
            Assert.Equal(BarLook.Dimmed, window.Visual.Look);
        }
        finally
        {
            window.Close();
        }
    }

    [WpfFact]
    public async Task M1_021_Context_menu_keeps_bar_awake_and_close_restarts_idle()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Show();
        var button = (Button)window.FindName("SettingsButton");
        var menu = button.ContextMenu!;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            menu.PlacementTarget = button;
            menu.IsOpen = true;
            SimulateIdle(window);
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            menu.Closed += (_, _) => closed.TrySetResult();
            Idle(window).Activity(Environment.TickCount64 - 6000);
            menu.IsOpen = false;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Poll(window);
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            Assert.Equal(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
        }
        finally
        {
            menu.IsOpen = false;
            window.Close();
        }
    }

    [WpfFact]
    public async Task M1_021_Resizing_a_dimmed_bar_restores_opacity_and_clicks()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            SimulateIdle(window);
            Assert.Equal(BarLook.Dimmed, window.Visual.Look);
            Assert.NotEqual(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
            window.ShowAdvancedForSnapshot();
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Poll(window);
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            Assert.Equal(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
            await Task.Delay(((Duration)window.FindResource("Motion.Normal")).TimeSpan + TimeSpan.FromMilliseconds(150));
            Assert.Equal(1.0, ((FrameworkElement)window.FindName("BarContent")).Opacity);
        }
        finally
        {
            window.Close();
        }
    }

    [WpfFact]
    public void M1_020_Toolbar_labels_follow_the_menu_checkmark()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        try
        {
            var settings = new Storage.AppSettings();
            var item = (MenuItem)window.FindName("LabelsItem");
            var label = (TextBlock)window.FindName("RecordLabel");
            window.Bind(settings);
            Assert.True(item.IsChecked);
            Assert.Equal(Visibility.Visible, label.Visibility);
            foreach (var show in new[] { false, true })
            {
                item.IsChecked = show;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(show, settings.BarLabels);
                Assert.Equal(show ? Visibility.Visible : Visibility.Collapsed, label.Visibility);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [WpfFact]
    public async Task M1_020_Taskbar_activation_wakes_the_idle_bar()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            SimulateIdle(window);
            Assert.Equal(BarLook.Dimmed, window.Visual.Look);
            AssertTaskbarButton(window);
            window.WindowState = WindowState.Minimized;
            window.WindowState = WindowState.Normal;
            Assert.Equal(BarLook.Awake, window.Visual.Look);
            Assert.Equal(0u, BarNative.ExStyle(window.Handle) & WsExTransparent);
            AssertTaskbarButton(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertTaskbarButton(MainWindow window)
    {
        Assert.True(window.ShowInTaskbar);
        Assert.Equal(WsExAppWindow, BarNative.ExStyle(window.Handle) & (WsExAppWindow | WsExToolWindow));
    }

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
            AssertTaskbarButton(window);
            Assert.True((ex & WsExNoActivate) != 0, "WS_EX_NOACTIVATE missing (the bar would take focus from a game)");
            Assert.True((ex & WsExTransparent) == 0, "the awake bar must not be click-through");
            Assert.True(window.ExcludedFromCapture);
            Assert.Equal(WdaExcludeFromCapture, BarNative.DisplayAffinity(hwnd));
            Assert.True(window.Topmost);
            Assert.NotEqual(hwnd, KeyState.ForegroundWindow());

            // Bar keyboard mode removes WS_EX_NOACTIVATE and puts it back.
            window.SetKeyboardMode(true);
            AssertTaskbarButton(window);
            Assert.True((BarNative.ExStyle(hwnd) & WsExNoActivate) == 0);
            window.SetKeyboardMode(false);
            AssertTaskbarButton(window);
            Assert.True((BarNative.ExStyle(hwnd) & WsExNoActivate) != 0);
        }
        finally
        {
            window.Close();
        }
    }
}
