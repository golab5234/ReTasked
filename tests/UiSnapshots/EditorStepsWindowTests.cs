using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;
using MouseButton = ReTasked.Core.Model.MouseButton;

namespace ReTasked.UiSnapshots;

public class EditorStepsWindowTests
{
    private static readonly MonitorInfo Screen = new("primary", new PixelRect(0, 0, 1920, 1080), 96, true);

    private static MouseTarget At(int x, int y) => MouseTarget.FromScreen(x, y, Screen);

    /// <summary>A short everyday macro: a movement, a click, a rest, a key, a drag with the wheel, a wait and a text.</summary>
    private static Macro Everyday()
    {
        var m = new Macro();
        for (var i = 0; i < 48; i++) { m.Actions.Add(new MouseMoveAction(i * 17_000, At(200 + (i * 13), 300 + (i * 3)))); }
        m.Actions.AddRange(
        [
            new MouseButtonAction(1_050_000, MouseButton.Left, true, At(836, 452)),
            new MouseButtonAction(1_130_000, MouseButton.Left, false, At(836, 452)),
            new KeyAction(1_500_000, 0x45, 18, false, true),
            new KeyAction(2_700_000, 0x45, 18, false, false),
            new KeyAction(2_900_000, 0xA2, 29, false, true),
            new WheelAction(3_000_000, -360, false),
            new KeyAction(3_100_000, 0xA2, 29, false, false),
            new PixelWaitAction(4_000_000, 900, 500, Screen, 0x30A46C, 10, 30_000, PixelTimeoutAction.Stop, false),
            new TypeTextAction(4_250_000, "Dzie\u0144 dobry, wysy\u0142am raport za grudzie\u0144.\nPozdrawiam"),
        ]);
        return m;
    }

    private static void Click(Window w, string name) => ((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static T Get<T>(Window w, string name) => (T)w.FindName(name);
    private static void Idle(Window w) => w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static string[] Lines(Window w) => Get<ListBox>(w, "Timeline").Items.Cast<object>().Select(i => Plain(i.ToString()!)).ToArray();
    private static string Plain(string text) => text.Replace('\u00A0', ' ');

    private static void In(string language, Action test)
    {
        var (culture, ui) = (CultureInfo.CurrentCulture, Loc.Culture);
        CultureInfo.CurrentCulture = Loc.Culture = CultureInfo.GetCultureInfo(language == "pl" ? "pl-PL" : "en-US");
        try { test(); }
        finally { (CultureInfo.CurrentCulture, Loc.Culture) = (culture, ui); }
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (var child in Tree(VisualTreeHelper.GetChild(root, i))) { yield return child; }
        }
    }

    /// <summary>Texts and buttons that got less room than they need. What only has to be scrolled to does not count.</summary>
    private static string[] Cut(Visual root) => Tree(root).OfType<FrameworkElement>()
        .Where(e => e.IsVisible && e is TextBlock or Button && LayoutInformation.GetLayoutClip(e) is { } clip
            && (clip.Bounds.Width < e.ActualWidth - 0.5 || clip.Bounds.Height < e.ActualHeight - 0.5))
        .Select(e => e.Name + ": " + ((e as TextBlock)?.Text ?? AutomationProperties.GetName(e))).ToArray();

    private static void AssertFits(Window w)
    {
        var root = Get<Grid>(w, "Root");
        foreach (var name in new[] { "AddPanel", "StepsPanel", "DetailsPanel" })
        {
            var panel = Get<Border>(w, name);
            var box = panel.TransformToAncestor(root).TransformBounds(new Rect(panel.RenderSize));
            Assert.True(box.Width > 120 && box.Height > 120 && box.Left >= -0.5 && box.Right <= root.ActualWidth + 0.5 && box.Bottom <= root.ActualHeight + 0.5, $"{name}: {box} in {root.RenderSize}");
            foreach (var text in Tree(panel).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0))
            {
                var place = text.TransformToAncestor(panel).TransformBounds(new Rect(text.RenderSize));
                Assert.True(place.Left >= -0.5 && place.Right <= panel.ActualWidth + 0.5, $"{name}, \"{text.Text}\": {place} in {panel.RenderSize}");
            }
        }

        Assert.Empty(Cut(root));
        foreach (var button in new[] { "Apply", "Reject" })
        {
            var b = Get<Button>(w, button);
            var box = b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize));
            Assert.True(box.Right <= root.ActualWidth + 0.5 && box.Bottom <= root.ActualHeight + 0.5, button);
        }
    }

    public static TheoryData<AppTheme, string, bool, double> Looks()
    {
        var all = new TheoryData<AppTheme, string, bool, double>();
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light, AppTheme.HighContrast })
        {
            foreach (var language in new[] { "pl", "en" })
            {
                foreach (var small in new[] { false, true }) { all.Add(theme, language, small, 1); }
            }
        }

        all.Add(AppTheme.Dark, "pl", true, 1.25);
        all.Add(AppTheme.Dark, "en", true, 1.25);
        return all;
    }

    [WpfTheory]
    [MemberData(nameof(Looks))]
    public void M2_064_The_three_sections_fit_in_every_size_theme_and_language(AppTheme theme, string language, bool small, double size) => In(language, () =>
    {
        var w = new EditorWindow(Everyday(), _ => false, ThemeResources.Create(theme));
        if (small) { (w.Width, w.Height) = (w.MinWidth, w.MinHeight); }
        ((FrameworkElement)w.Content).LayoutTransform = new ScaleTransform(size, size);
        w.Show();
        var list = Get<ListBox>(w, "Timeline");
        var tag = $"{theme}-{language}-{(small ? "small" : "normal")}{(size > 1 ? "-large" : "")}";
        for (var i = 0; i < list.Items.Count; i++)
        {
            list.SelectedIndex = i;
            list.ScrollIntoView(list.SelectedItem);
            Idle(w);
            AssertFits(w);
            foreach (var scale in i is 1 or 4 or 6 ? new[] { 1, 1.5, 2.5 } : [])
            {
                Snapshot.SavePng(Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(w, 0), scale, scale),
                    Path.Combine(Repo.Artifacts("ui"), $"steps-{tag}-{i}-{(int)(scale * 100)}.png"));
            }
        }

        // Errors and an open movement.
        list.SelectedIndex = 1;
        Get<TextBox>(w, "First").Text = "x";
        Get<TextBox>(w, "Delay").Text = "-5";
        Click(w, "Undo");
        Idle(w);
        AssertFits(w);
        TypeTextWindowTests.Snap(w, $"steps-{tag}-error");
        Get<TextBox>(w, "First").Text = "836";
        Get<TextBox>(w, "Delay").Text = "250";
        list.SelectedIndex = 0;
        Click(w, "ShowPoints");
        list.SelectedIndex = 3;
        Idle(w);
        AssertFits(w);
        TypeTextWindowTests.Snap(w, $"steps-{tag}-points");
        Click(w, "Undo"); // the only change was the pause
        w.Close();
    });

    [WpfTheory]
    [InlineData("pl", false)]
    [InlineData("en", false)]
    [InlineData("pl", true)]
    [InlineData("en", true)]
    public void M2_064_The_other_states_fit_too(string language, bool small) => In(language, () =>
    {
        var game = new Macro();
        for (var i = 0; i < 40; i++) { game.Actions.Add(new MouseDeltaAction(i * 8000, 12, -3)); }
        game.Actions.AddRange([new MouseButtonAction(900_000, MouseButton.Right, true, At(5, 5)), new MouseButtonAction(1_900_000, MouseButton.Right, false, At(5, 5))]);
        var unknown = new Macro { Actions = { new WheelAction(0, 120, false), new UnknownAction(1000, "futureThing", [], true) } };
        var window = MouseTarget.ForWindow(new WindowPoint(new WindowRef("Notatki - Notatnik", "Notepad", "Notepad.exe", 800, 600, 96), 120, 45));
        var inside = new Macro { Actions = { new MouseMoveAction(0, window), new MouseButtonAction(50_000, MouseButton.X1, true, window), new MouseButtonAction(90_000, MouseButton.X1, false, window) } };
        foreach (var (name, macro, act) in new (string, Macro, Action<EditorWindow>)[]
        {
            ("game", game, _ => { }),
            ("game-click", game, w => Get<ListBox>(w, "Timeline").SelectedIndex = 1),
            ("empty", new Macro(), _ => { }),
            ("unknown", unknown, w => Get<ListBox>(w, "Timeline").SelectedIndex = 1),
            ("window", inside, w => Get<ListBox>(w, "Timeline").SelectedIndex = 1),
            ("several", Everyday(), w => Get<ListBox>(w, "Timeline").SelectAll()),
            ("held", Everyday(), w => Get<ListBox>(w, "Timeline").SelectedIndex = 3),
            ("group", Everyday(), _ => { }),
            ("text", Everyday(), w => Get<ListBox>(w, "Timeline").SelectedIndex = 7),
        })
        {
            var w = new EditorWindow(macro, _ => false, ThemeResources.Create(AppTheme.Dark));
            if (small) { (w.Width, w.Height) = (w.MinWidth, w.MinHeight); }
            w.Show();
            act(w);
            Idle(w);
            AssertFits(w);
            TypeTextWindowTests.Snap(w, $"state-{name}-{language}-{(small ? "small" : "normal")}");
            w.Close();
        }
    });

    [WpfFact]
    public void M2_062_Steps_are_said_in_plain_words() => In("en", () =>
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        Assert.Equal(
        [
            "Mouse move to (811, 441), 0.8 s",
            "Click the left button at (836, 452)",
            "Hold the key E for 1.2 s",
            "Press and hold the key Left Ctrl",
            "Scroll down (360)",
            "Release the key Left Ctrl",
            "Wait for the colour #30A46C at (900, 500), at most 30 s, then stop the macro",
        ], Lines(w)[..7]);
        Assert.StartsWith("Type the text \"Dzie\u0144 dobry", Lines(w)[7], StringComparison.Ordinal);
        Click(w, "ShowPoints");
        Assert.Equal("Point 48 of 48: (811, 441)", Lines(w)[48]);
        Assert.Equal(56, Lines(w).Length);
        Click(w, "ShowPoints");
        Assert.Equal(8, Lines(w).Length);
    });

    [WpfFact]
    public void M2_062_The_arrow_keys_open_and_close_a_movement()
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        var list = Get<ListBox>(w, "Timeline");
        void Press(Key key) => list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Press(Key.Left);
        Assert.Equal(8, list.Items.Count);
        Press(Key.Right);
        Assert.Equal(56, list.Items.Count);
        list.SelectedIndex = 10;
        Press(Key.Left); // from a point to its movement
        Assert.Equal((0, 56), (list.SelectedIndex, list.Items.Count));
        Press(Key.Left);
        Assert.Equal((0, 8), (list.SelectedIndex, list.Items.Count));
        w.Close();
    }

    [WpfFact]
    public void M2_062_Apply_without_an_edit_hands_over_the_same_actions()
    {
        var source = Everyday();
        Macro? applied = null;
        var w = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        Click(w, "ShowPoints");
        Get<ListBox>(w, "Timeline").SelectedIndex = 20;
        Assert.False(Get<Button>(w, "Apply").IsEnabled); // nothing to apply; the click below goes around that
        Click(w, "Apply");
        Assert.Equal(source.Actions.Count, applied!.Actions.Count);
        Assert.All(source.Actions.Zip(applied.Actions), p => Assert.Same(p.First, p.Second));
    }

    [WpfFact]
    public void M2_062_A_point_and_a_whole_movement_can_be_changed_and_deleted()
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        Click(w, "ShowPoints");
        list.SelectedIndex = 1; // the first point: the movement stays open when its ends go
        Click(w, "Remove");
        Assert.Equal(55, list.Items.Count);
        list.SelectedIndex = 47;
        Click(w, "Remove");
        Assert.Equal(54, list.Items.Count);
        list.SelectedIndex = 0;
        Get<TextBox>(w, "Delay").Text = "700";
        Click(w, "Remove"); // the whole movement
        Assert.Equal(7, list.Items.Count);
        for (var i = 0; i < 4; i++) { Click(w, "Undo"); }
        Assert.False(Get<Button>(w, "Undo").IsEnabled);
        list.SelectAll();
        Click(w, "Remove");
        Assert.Empty(list.Items);
        Assert.False(Get<Button>(w, "Apply").IsEnabled);
        Click(w, "AddKey");
        Assert.Single(list.Items);
        Assert.True(Get<Button>(w, "Apply").IsEnabled);
    }

    [WpfTheory]
    [InlineData("AddKey", 2)]
    [InlineData("AddTyped", 1)]
    [InlineData("AddButton", 2)]
    [InlineData("AddMove", 1)]
    [InlineData("AddWheel", 1)]
    [InlineData("AddColor", 1)]
    [InlineData("AddDelta", 0)] // not in the same macro as a mouse move
    public void M2_063_Every_kind_of_step_is_added_below_the_selected_one(string button, int actions)
    {
        var source = Everyday();
        Macro? applied = null;
        var w = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        list.SelectedIndex = 1;
        Click(w, button);
        Assert.Equal(8 + Math.Min(actions, 1), list.Items.Count);
        Assert.Equal(actions == 0 ? 1 : 2, list.SelectedIndex);
        Click(w, "Apply");
        Assert.Equal(source.Actions.Count + actions, applied!.Actions.Count);
        Assert.Equal(source.Actions[50..].Select(a => a.GetType()), applied.Actions[^(source.Actions.Count - 50)..].Select(a => a.GetType()));
        if (actions == 0) { Assert.Equal(Loc.Get("Editor.Mixed"), Get<TextBlock>(w, "Status").Text); }
    }

    [WpfFact]
    public void M2_063_What_a_key_does_is_chosen_in_the_details_and_never_leaves_it_down()
    {
        Macro? applied = null;
        var w = new EditorWindow(Everyday(), m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        var press = Get<ComboBox>(w, "PressChoice");
        list.SelectedIndex = 2;
        Assert.Equal(0, press.SelectedIndex);
        press.SelectedIndex = 1;
        Assert.Equal(9, list.Items.Count); // press and hold, then the release
        Click(w, "AddWheel");
        Assert.Equal(10, list.Items.Count);
        list.SelectedIndex = 2;
        press.SelectedIndex = 0;
        Assert.Equal(9, list.Items.Count);
        list.SelectedIndex = 4;
        Click(w, "Remove"); // Ctrl down: its release goes too, and the editor says so
        Assert.Equal(7, list.Items.Count);
        Assert.Equal(Loc.Get("Editor.Partner"), Get<TextBlock>(w, "Status").Text);
        Click(w, "Apply");
        Assert.Equal(applied!.Actions.OfType<KeyAction>().Count(k => k.Down), applied.Actions.OfType<KeyAction>().Count(k => !k.Down));
    }

    [WpfFact]
    public void M2_063_The_selection_stays_on_the_right_step_when_a_partner_goes()
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        list.SelectedIndex = 5; // Ctrl up; its press is two steps above
        Click(w, "Remove");
        Assert.Equal(6, list.Items.Count);
        Assert.Equal(4, list.SelectedIndex); // the colour wait that came after it
        Assert.Equal(Visibility.Visible, Get<FrameworkElement>(w, "PixelPanel").Visibility);
    }

    [WpfFact]
    public void M2_062_Marked_points_of_an_open_movement_count_and_not_the_whole_of_it()
    {
        Macro? applied = null;
        var w = new EditorWindow(Everyday(), m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        Click(w, "ShowPoints");
        list.SelectedItems.Add(list.Items[1]); // the movement and its first point
        Assert.Equal(2, list.SelectedItems.Count);
        Click(w, "Remove");
        Assert.Equal(55, list.Items.Count);
        Click(w, "Apply");
        Assert.Equal(47, applied!.Actions.OfType<MouseMoveAction>().Count());
    }

    [WpfFact]
    public void M2_064_Pointing_ends_with_the_step_it_was_started_for()
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        list.SelectedIndex = 6;
        Click(w, "PickButton");
        var key = new MSG { message = 0x100, wParam = 0x41 };
        Assert.True(ComponentDispatcher.RaiseThreadMessage(ref key)); // pointing takes the keys
        list.SelectedIndex = 4;
        Assert.False(ComponentDispatcher.RaiseThreadMessage(ref key));
        list.SelectedIndex = 6;
        Click(w, "PickButton");
        Click(w, "AddWheel");
        Assert.False(ComponentDispatcher.RaiseThreadMessage(ref key));
    }

    [WpfFact]
    public void M2_064_A_wrong_value_is_explained_at_its_field_and_the_bottom_line_says_what_is_open() => In("en", () =>
    {
        var w = new EditorWindow(Everyday(), _ => false, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        var list = Get<ListBox>(w, "Timeline");
        var apply = Get<Button>(w, "Apply");
        var state = Get<TextBlock>(w, "StateTitle");
        Assert.Equal((Loc.Get("Editor.State.Same"), Loc.Get("Editor.Close")), (state.Text, Get<Button>(w, "Reject").Content));
        list.SelectedIndex = 6;
        var tolerance = Get<Field>(w, "ToleranceField");
        var box = Get<TextBox>(w, "ToleranceBox");
        box.Text = "300";
        Assert.Null(tolerance.Error); // not yet: still typing
        Assert.True(apply.IsEnabled);
        list.SelectedIndex = 0;
        Assert.Equal(6, list.SelectedIndex);
        Assert.Contains("255", tolerance.Error, StringComparison.Ordinal);
        Assert.Contains("255", AutomationProperties.GetHelpText(box), StringComparison.Ordinal);
        Assert.Null(Get<Field>(w, "TimeoutField").Error);
        Assert.Equal(Loc.Get("Editor.State.Wrong"), state.Text);
        Assert.False(apply.IsEnabled);
        box.Text = "20";
        Assert.Null(tolerance.Error);
        Assert.Equal((Loc.Get("Editor.State.Changed"), Loc.Get("Editor.Reject")), (state.Text, Get<Button>(w, "Reject").Content));
        list.SelectedIndex = 0;
        Click(w, "Undo");
        Assert.Equal(Loc.Get("Editor.State.Same"), state.Text);
        w.Close();
    });

    [WpfFact]
    public void M2_064_Only_the_fields_of_the_selected_step_are_shown()
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        var list = Get<ListBox>(w, "Timeline");
        string[] all = ["PressField", "KeyPanel", "ButtonField", "TextPanel", "PickPanel", "WheelField", "PlaceField", "PixelPanel", "GroupPanel", "DelayField", "HoldField"];
        string[][] expected =
        [
            ["GroupPanel", "DelayField"],
            ["PressField", "ButtonField", "PlaceField", "DelayField", "HoldField"],
            ["PressField", "KeyPanel", "DelayField", "HoldField"],
            ["PressField", "KeyPanel", "DelayField"],
            ["WheelField", "PlaceField", "DelayField"],
            ["PressField", "KeyPanel", "DelayField"],
            ["PickPanel", "PlaceField", "PixelPanel", "DelayField"],
            ["TextPanel", "DelayField"],
        ];
        for (var i = 0; i < expected.Length; i++)
        {
            list.SelectedIndex = i;
            Assert.Equal(expected[i], all.Where(n => Get<FrameworkElement>(w, n).Visibility == Visibility.Visible));
        }

        list.SelectAll();
        Assert.Equal(["DelayField"], all.Where(n => Get<FrameworkElement>(w, n).Visibility == Visibility.Visible));
    }

    [WpfFact]
    public void M2_064_Every_control_has_a_name_for_a_screen_reader() => In("pl", () =>
    {
        var w = new EditorWindow(Everyday(), _ => true, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        var list = Get<ListBox>(w, "Timeline");
        for (var i = 0; i < list.Items.Count; i++)
        {
            list.SelectedIndex = i;
            Idle(w);
            foreach (var control in Tree(Get<Grid>(w, "Root")).OfType<Control>().Where(c => c.IsVisible && c is TextBox or ComboBox or Button or ListBoxItem or ListBox))
            {
                if (control.TemplatedParent is ScrollBar or ComboBox) { continue; }
                Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(control).GetName()), $"{control.GetType().Name} {control.Name} at step {i}");
            }
        }

        Assert.Equal("Krok 1, Ruch myszy do (811, 441), 0,8 s, punkty ukryte: 48, strza\u0142ka w prawo je pokazuje",
            Plain(AutomationProperties.GetName(list.ItemContainerGenerator.ContainerFromIndex(0) ?? throw new InvalidOperationException("not shown"))));
        w.Close();
    });

    [WpfFact]
    public void M2_062_An_edit_in_a_macro_of_100000_events_stays_quick()
    {
        var m = new Macro();
        for (var i = 0; i < 100_000; i++)
        {
            m.Actions.Add(i % 20 == 19 ? new WheelAction(i * 8000L, 120, false) : new MouseMoveAction(i * 8000L, At(i % 1900, i % 1000)));
        }

        var w = new EditorWindow(m, _ => true, ThemeResources.Create(AppTheme.Dark));
        w.Show();
        Idle(w);
        var list = Get<ListBox>(w, "Timeline");
        Assert.Equal(10_000, list.Items.Count);
        var slowest = TimeSpan.Zero;
        foreach (var step in new Action[]
        {
            () => list.SelectedIndex = 5001,
            () => { Get<TextBox>(w, "Delay").Text = "33"; list.SelectedIndex = 5000; },
            () => Click(w, "ShowPoints"),
            () => Click(w, "AddWheel"),
            () => Click(w, "Remove"),
            () => Click(w, "Undo"),
        })
        {
            var clock = Stopwatch.StartNew();
            step();
            Idle(w);
            if (clock.Elapsed > slowest) { slowest = clock.Elapsed; }
        }

        while (Get<Button>(w, "Undo").IsEnabled) { Click(w, "Undo"); }
        w.Close();
        File.WriteAllText(Path.Combine(Repo.Artifacts("ui"), "steps-100000.txt"), $"{slowest.TotalMilliseconds:0} ms");
        Assert.True(slowest < TimeSpan.FromSeconds(3), $"{slowest.TotalMilliseconds:0} ms"); // generous for slow test machines
    }
}
