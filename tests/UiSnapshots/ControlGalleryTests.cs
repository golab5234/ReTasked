using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Platform.Shell;
using ReTasked.Themes;
using Xunit;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace ReTasked.UiSnapshots;

/// <summary>Every control of the app in one real window, in each theme, with a drop-down list, a menu with a submenu and a tooltip OPEN, captured from the screen
/// (RenderTargetBitmap cannot see popups). artifacts/ui/controls-*.png. The bar itself is excluded from screen capture on purpose, so the gallery uses an ordinary window.</summary>
public class ControlGalleryTests
{
    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void M1_041_Control_gallery_renders_with_open_popups(AppTheme theme)
    {
        var resources = ThemeResources.Create(theme);
        var anchorCombo = new ComboBox { Width = 200, SelectedIndex = 1 };
        foreach (var s in new[] { "Auto", "Desktop (positions)", "Game (raw movement)", "Window on top" })
        {
            anchorCombo.Items.Add(new ComboBoxItem { Content = s });
        }

        var focusBox = new TextBox { Text = "focused field", Width = 200 };
        var primary = new Button { Content = "Start", Style = (Style)resources["PrimaryButton"] };
        var menuAnchor = new Border { Width = 40, Height = 24, Margin = new Thickness(140, 150, 8, 8), HorizontalAlignment = HorizontalAlignment.Left };
        var menu = new ContextMenu { PlacementTarget = menuAnchor, Placement = PlacementMode.Right };
        menu.Items.Add(new MenuItem { Header = "Dim when idle", IsCheckable = true, IsChecked = true });
        menu.Items.Add(new MenuItem { Header = "Show labels under icons", IsCheckable = true });
        var move = new MenuItem { Header = "Move bar to" };
        move.Items.Add(new MenuItem { Header = "Top left" });
        move.Items.Add(new MenuItem { Header = "Top center" });
        menu.Items.Add(move);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Import .rec" });
        menu.Items.Add(new MenuItem { Header = "Exit", IsEnabled = false });

        var left = new StackPanel { Margin = new Thickness(16) };
        left.Children.Add(Row("TextBox", focusBox, new TextBox { Text = "disabled", IsEnabled = false, Width = 120 }));
        left.Children.Add(Row("Number + unit", new TextBox { Text = "1000", Width = 72, TextAlignment = TextAlignment.Right }, new TextBlock { Text = "ms", VerticalAlignment = VerticalAlignment.Center }));
        left.Children.Add(Row("ComboBox", anchorCombo, new ComboBox { Width = 120, IsEnabled = false }));
        left.Children.Add(Row("CheckBox", new CheckBox { Content = "off" }, new CheckBox { Content = "on", IsChecked = true }, new CheckBox { Content = "disabled", IsEnabled = false }));
        left.Children.Add(Row("RadioButton", new RadioButton { Content = "A", IsChecked = true, GroupName = "g" }, new RadioButton { Content = "B", GroupName = "g" }));
        left.Children.Add(Row("Buttons", new Button { Content = "Pick point" }, primary, new Button { Content = "Disabled", IsEnabled = false }));
        left.Children.Add(menuAnchor); // the menu opens to its right, inside the window
        left.Children.Add(new Border { Height = 150 }); // room for the open list under the combo box

        var list = new ListBox { Height = 120, Width = 240, SelectedIndex = 1 };
        for (var i = 1; i <= 12; i++)
        {
            list.Items.Add("Action " + i + ": key down");
        }

        var right = new StackPanel { Margin = new Thickness(16) };
        right.Children.Add(new TextBlock { Text = "ListBox + scroll bar", Foreground = (Brush)resources["Brush.Text.Secondary"], Margin = new Thickness(0, 0, 0, 6) });
        right.Children.Add(list);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        var window = new Window
        {
            Width = 760,
            Height = 620,
            Left = 40,
            Top = 40,
            ShowInTaskbar = false,
            Topmost = true,
            WindowStyle = WindowStyle.ToolWindow,
            Background = (Brush)resources["Brush.Surface.Base"],
            Content = grid,
        };
        System.Windows.Documents.TextElement.SetForeground(window, (Brush)resources["Brush.Text.Primary"]);
        window.Resources.MergedDictionaries.Add(resources);
        window.Show();
        BarNative.SetDarkTitleBar(new WindowInteropHelper(window).Handle, theme == AppTheme.Dark);
        try
        {
            Pump();
            focusBox.Focus();
            anchorCombo.IsDropDownOpen = true;
            var tip = new ToolTip { Content = "Tooltip: the largest random shift of every action time", PlacementTarget = primary, Placement = PlacementMode.Bottom, IsOpen = true };
            var path = Path.Combine(Repo.Artifacts("ui"), "controls-" + theme.ToString().ToLowerInvariant() + ".png");
            Capture(window, path);
            tip.IsOpen = false;
            anchorCombo.IsDropDownOpen = false;
            Pump();

            // the menu in a second shot: a combo box list and a menu cannot both hold the mouse capture
            menu.IsOpen = true;
            move.IsSubmenuOpen = true;
            Capture(window, Path.Combine(Repo.Artifacts("ui"), "menu-" + theme.ToString().ToLowerInvariant() + ".png"));
            menu.IsOpen = false;
            Assert.True(new FileInfo(path).Length > 1000);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The derived colours stay readable: text on the state fills, on the accent, on a selected row; control borders at least 3:1 (WCAG 1.4.11).</summary>
    [WpfTheory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void M1_041_Derived_colours_are_readable(AppTheme theme)
    {
        var r = ThemeResources.Create(theme);
        Color C(string key) => (Color)r["Color." + key];
        var failures = new List<string>();
        void AtLeast(string what, Color a, Color b, double min)
        {
            var ratio = ThemeService.Contrast(a, b);
            if (ratio < min)
            {
                failures.Add($"{theme} {what}: {ratio:F2} < {min}");
            }
        }

        AtLeast("on state fill (recording)", C("Bar.OnState"), C("State.Recording"), 4.5);
        AtLeast("on state fill (playing)", C("Bar.OnState"), C("State.Playing"), 4.5);
        AtLeast("on accent", C("OnAccent"), C("Accent"), 4.5);
        AtLeast("selected row text", C("OnSelected"), C("Selected"), 4.5);
        foreach (var surface in new[] { "Surface.Base", "Surface.Raised", "Surface.Overlay" })
        {
            AtLeast("control border on " + surface, C("Stroke.Control"), C(surface), 3.0);
        }

        foreach (var fill in new[] { "Bar.PrimaryRest", "Bar.Hover", "Bar.Pressed" })
        {
            AtLeast("text on " + fill, C("Text.Primary"), C(fill), 4.5);
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    private static StackPanel Row(string label, params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
        foreach (var item in items)
        {
            if (item is FrameworkElement fe && fe is not TextBlock)
            {
                fe.Margin = new Thickness(0, 4, 8, 4);
            }

            row.Children.Add(item);
        }

        return row;
    }

    /// <summary>Waits for open popups to paint, then copies the window's own rectangle from the screen (never more of the desktop than the window).</summary>
    private static void Capture(Window window, string path)
    {
        for (var i = 0; i < 6; i++)
        {
            Pump();
            Thread.Sleep(150);
        }

        var r = BarNative.WindowRect(new WindowInteropHelper(window).Handle);
        using var bmp = new Bitmap(r.Width, r.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.X, r.Y, 0, 0, new System.Drawing.Size(bmp.Width, bmp.Height));
        bmp.Save(path, ImageFormat.Png);
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
}
