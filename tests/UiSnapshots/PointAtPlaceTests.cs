using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Ports;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Shell;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;
using MouseButton = ReTasked.Core.Model.MouseButton;

namespace ReTasked.UiSnapshots;

/// <summary>Pointing at the place of a click instead of typing its pixels.</summary>
public class PointAtPlaceTests
{
    private sealed class OneWindow : IWindowSource
    {
        public bool Reached { get; set; } = true;
        public string Title { get; set; } = "Game";
        public IReadOnlyList<WindowIdentity> Visible() => [Identify(-5)!];
        public WindowIdentity? Identify(nint handle) => new(handle, Title, "Game", "game.exe");
        public WindowView? View(nint handle) => new(new PixelPoint(100, 50), 640, 480, false);
        public bool Reaches(nint handle, PixelPoint point) => Reached;
        public bool ReachesCursor(nint handle) => true;
        public bool InFront(nint handle) => true;
    }

    private static readonly MonitorInfo Main = Win32MonitorSource.Current().Primary;
    private static PixelPoint Inside(int x, int y) => new(Main.Bounds.X + x, Main.Bounds.Y + y);
    private static MouseTarget At(int x, int y) => MouseTarget.FromScreen(Inside(x, y).X, Inside(x, y).Y, Main);
    private static T Get<T>(Window w, string name) => (T)w.FindName(name);
    private static void Click(Window w, string name) => Get<Button>(w, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static Macro OneClick(MouseTarget at) => new()
    {
        Actions = { new MouseButtonAction(0, MouseButton.Left, true, at), new MouseButtonAction(80_000, MouseButton.Left, false, at), new WheelAction(90_000, 120, false) },
    };

    /// <summary>An editor whose user points at a place when the returned action is called.</summary>
    private static (EditorWindow Editor, Func<Macro?> Applied, Action<PixelPoint?> Answer) Open(Macro macro, IWindowSource? windows = null)
    {
        Macro? applied = null;
        Action<PixelPoint?>? answer = null;
        var editor = new EditorWindow(macro, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark))
        {
            Windows = windows ?? new OneWindow(),
            PointAt = done => { answer = done; return () => done(null); },
        };
        editor.Show();
        return (editor, () => applied, p => answer!(p));
    }

    [WpfFact]
    public void M2_065_The_press_and_its_release_go_to_the_place_the_user_pointed_at()
    {
        var (w, applied, answer) = Open(OneClick(At(10, 10)));
        Click(w, "PointButton");
        Assert.False(w.IsVisible); // it could cover the place
        answer(Inside(321, 123));
        Assert.True(w.IsVisible);
        Assert.Equal(Loc.Get("Editor.State.Changed"), Get<TextBlock>(w, "StateTitle").Text);
        Assert.Contains("321", Get<TextBlock>(w, "Status").Text, StringComparison.Ordinal);
        Click(w, "Apply");
        Assert.Equal([Inside(321, 123), Inside(321, 123)], applied()!.Actions.OfType<MouseButtonAction>().Select(b => new PixelPoint(b.Target.X, b.Target.Y)));
        Assert.Equal(Main.Id, ((MouseButtonAction)applied()!.Actions[0]).Target.Monitor.Id);
    }

    [WpfFact]
    public void M2_065_Cancelling_changes_nothing_and_brings_the_editor_back()
    {
        var (w, _, answer) = Open(OneClick(At(10, 10)));
        Click(w, "PointButton");
        answer(null);
        Assert.True(w.IsVisible);
        Assert.False(Get<Button>(w, "Undo").IsEnabled);
        Click(w, "PointButton");
        w.CancelPointing();
        Assert.True(w.IsVisible);
        Assert.False(Get<Button>(w, "Apply").IsEnabled);
        w.Close();
    }

    [WpfFact]
    public void M2_065_Pointing_does_not_start_while_something_plays_and_ends_when_it_starts()
    {
        var (w, _, _) = Open(OneClick(At(10, 10)));
        var idle = false;
        w.CanPick = () => idle;
        Click(w, "PointButton");
        Assert.True(w.IsVisible);
        Assert.Equal(Loc.Get("Editor.Pixel.NotIdle"), Get<TextBlock>(w, "Status").Text);
        idle = true;
        Click(w, "PointButton");
        Assert.False(w.IsVisible);
        idle = false;
        var frame = new System.Windows.Threading.DispatcherFrame();
        w.IsVisibleChanged += (_, _) => frame.Continue = false;
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        limit.Tick += (_, _) => frame.Continue = false;
        limit.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        limit.Stop();
        Assert.True(w.IsVisible);
        w.Close();
    }

    [WpfFact]
    public void M2_065_A_wrong_number_in_the_place_does_not_stop_pointing()
    {
        var (w, applied, answer) = Open(OneClick(At(10, 10)));
        Get<TextBox>(w, "First").Text = "abc";
        Click(w, "PointButton");
        Assert.False(w.IsVisible);
        answer(Inside(40, 50));
        Assert.Null(Get<Field>(w, "PlaceField").Error);
        Click(w, "Apply");
        Assert.Equal(Inside(40, 50).X, ((MouseButtonAction)applied()!.Actions[0]).Target.X);
    }

    [WpfFact]
    public void M2_065_In_a_window_the_place_counts_from_its_corner_and_takes_its_size()
    {
        var old = new WindowRef("Game", "Game", "game.exe", 800, 600, 96);
        var windows = new OneWindow();
        var (w, applied, answer) = Open(OneClick(MouseTarget.ForWindow(new WindowPoint(old, 5, 5))), windows);
        Click(w, "PointButton");
        windows.Reached = false; // another program lies there
        answer(new PixelPoint(300, 200));
        Assert.Contains("Game", Get<TextBlock>(w, "Status").Text, StringComparison.Ordinal);
        Assert.False(Get<Button>(w, "Undo").IsEnabled);
        windows.Reached = true;
        Click(w, "PointButton");
        answer(new PixelPoint(300, 200));
        windows.Title = "Other";
        Click(w, "PointButton");
        Assert.True(w.IsVisible); // the window is not open: said at once
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Loc.Get("State.WindowMissing"), old.ShortName), Get<TextBlock>(w, "Status").Text);
        Click(w, "Apply");
        foreach (var at in applied()!.Actions.OfType<MouseButtonAction>().Select(b => b.Target.InWindow!))
        {
            Assert.Equal((200, 150, 640, 480), (at.X, at.Y, at.Window.Width, at.Window.Height));
        }
    }

    [WpfFact]
    public void M2_065_Only_steps_with_a_place_can_be_pointed_and_a_new_click_starts_there()
    {
        var (w, _, _) = Open(OneClick(At(10, 10)));
        var button = Get<Button>(w, "PointButton");
        Assert.Equal(Loc.Get("Editor.Place.Point"), System.Windows.Automation.AutomationProperties.GetName(button));
        Get<ListBox>(w, "Timeline").SelectedIndex = 1;
        Assert.False(button.IsVisible);
        foreach (var add in new[] { "AddButton", "AddMove" })
        {
            Click(w, add);
            Assert.True(button.IsVisible && button.IsEnabled);
            Assert.Same(button, FocusManager.GetFocusedElement(w));
        }

        Click(w, "Apply");
    }

    [WpfFact]
    public void M2_065_The_cover_lies_over_the_whole_monitor_and_takes_the_click_itself()
    {
        PixelPoint? got = null;
        var times = 0;
        var w = new PointWindow(Main.Bounds, p => { got = p; times++; }, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        var handle = new WindowInteropHelper(w).Handle;
        Assert.Equal(Main.Bounds, BarNative.WindowRect(handle));
        Assert.True(new Win32WindowSource().Reaches(handle, Inside(Main.Bounds.Width / 2, Main.Bounds.Height / 2)));
        void Mouse(System.Windows.Input.MouseButton button, RoutedEvent what) => w.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, button) { RoutedEvent = what });
        Mouse(System.Windows.Input.MouseButton.Left, UIElement.MouseDownEvent);
        Assert.Equal(0, times); // not before the release, else the release would reach the program below
        Mouse(System.Windows.Input.MouseButton.Left, UIElement.MouseUpEvent);
        Assert.Equal(1, times);
        Assert.True(got is { } p && Win32MonitorSource.Current().Monitors.Any(m => m.Bounds.Contains(p.X, p.Y)));
        Mouse(System.Windows.Input.MouseButton.Right, UIElement.MouseDownEvent);
        Mouse(System.Windows.Input.MouseButton.Right, UIElement.MouseUpEvent);
        Assert.Equal((2, null), (times, got));
        w.Close();
    }

    [WpfFact]
    public void M2_065_The_editor_hides_behind_the_real_cover_and_comes_back_after_the_click()
    {
        Macro? applied = null;
        var w = new EditorWindow(OneClick(At(10, 10)), m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        PointWindow[] Covers() => PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<PointWindow>().Where(c => c.IsVisible).ToArray();
        Click(w, "PointButton");
        Assert.False(w.IsVisible);
        Assert.Equal(Win32MonitorSource.Current().Monitors.Count, Covers().Length);
        foreach (var what in new[] { UIElement.MouseDownEvent, UIElement.MouseUpEvent })
        {
            Covers()[0].RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = what });
        }

        Assert.True(w.IsVisible);
        Assert.Empty(Covers());
        Click(w, "Apply");
        var target = ((MouseButtonAction)applied!.Actions[0]).Target;
        Assert.NotEqual((At(10, 10).X, At(10, 10).Y), (target.X, target.Y));
        Assert.True(target.Monitor.Bounds.Contains(target.X, target.Y));
    }

    [WpfFact]
    public void M2_065_Pointing_covers_every_monitor_and_answers_once()
    {
        var before = Application.Current?.Windows.Count;
        var answers = new List<PixelPoint?>();
        var cancel = PointWindow.Open(ThemeResources.Create(AppTheme.Dark), answers.Add);
        cancel();
        cancel();
        Assert.Equal([null], answers);
        Assert.Equal(before, Application.Current?.Windows.Count);
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl", 1.0)]
    [InlineData(AppTheme.Light, "en", 1.5)]
    [InlineData(AppTheme.HighContrast, "pl", 2.5)]
    public void M2_065_The_hint_of_the_cover_can_be_read(AppTheme theme, string language, double scale)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            var w = new PointWindow(new PixelRect(Main.Bounds.X, Main.Bounds.Y, 900, 400), _ => { }, ThemeResources.Create(theme));
            w.Show();
            w.UpdateLayout();
            Snapshot.SavePng(Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(w, 0), scale, scale), Path.Combine(Repo.Artifacts("ui"), $"point-{theme}-{language}.png"));
            var hint = Get<Border>(w, "Hint");
            Assert.InRange(hint.ActualHeight, 40, 200);
            w.Close();
        }
        finally { Loc.Culture = culture; }
    }
}
