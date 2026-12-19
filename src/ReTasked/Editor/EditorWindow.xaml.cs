using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Model;
using ReTasked.Localization;
using ReTasked.Platform.Monitors;

namespace ReTasked.Editor;

public partial class EditorWindow : Window
{
    private readonly MacroEditor _edit;
    private readonly Func<Macro, bool> _apply;
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    private sealed record Row(MacroAction Action, bool GameMode)
    {
        public string Time => (Action.TimeUs / 1000m).ToString("0.###", Culture);

        public string Description => Action switch
        {
            KeyAction k => $"{Loc.Get("Editor.Key")} {MacroPreview.KeyName(k.Vk)} {State(k.Down)}",
            MouseButtonAction b when GameMode => $"{Loc.Get("Editor." + b.Button)} {State(b.Down)} {Loc.Get("Editor.AtCursor")}",
            MouseButtonAction b => $"{Loc.Get("Editor." + b.Button)} {State(b.Down)} ({b.Target.X}, {b.Target.Y})",
            MouseMoveAction m => $"{Loc.Get("Editor.Move")} ({m.Target.X}, {m.Target.Y})",
            MouseDeltaAction d => $"{Loc.Get("Editor.Delta")} ({d.Dx}, {d.Dy})",
            WheelAction w => $"{Loc.Get(w.Horizontal ? "Editor.Horizontal" : "Editor.Wheel")} {w.Delta}",
            _ => MacroPreview.Describe(Action),
        };

        private static string State(bool down) => Loc.Get(down ? "Editor.Down" : "Editor.Up");

        public override string ToString() => Time + " ms  " + Description;
    }

    public EditorWindow(Macro macro, Func<Macro, bool> apply, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        _edit = new MacroEditor(macro);
        _apply = apply;
        Kind.SelectedIndex = 0;
        Kind.IsEnabled = Insert.IsEnabled = !_edit.ReadOnly;
        Refresh(0);
    }

    private void Refresh(int index)
    {
        var game = _edit.GameMode;
        Timeline.ItemsSource = _edit.Actions.Select(a => new Row(a, game)).ToArray();
        Timeline.SelectedIndex = Math.Min(index, _edit.Actions.Count - 1);
        if (Timeline.SelectedItem is Row row)
        {
            Timeline.ScrollIntoView(row);
        }

        Remove.IsEnabled = Apply.IsEnabled = !_edit.ReadOnly && Timeline.SelectedIndex >= 0;
        Properties.Visibility = Apply.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = Loc.Get(_edit.ReadOnly ? "Editor.ReadOnly" : "Editor.Hint");
    }

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (Timeline.SelectedIndex < 0 && Timeline.Items.Count > 0)
        {
            Timeline.SelectedIndex = 0;
            return;
        }

        if (Timeline.SelectedItem is not Row row || _edit.ReadOnly)
        {
            return;
        }

        Delay.Text = (_edit.Delay(Timeline.SelectedIndex) / 1000m).ToString("0.###", Culture);
        var a = row.Action;
        var target = Target(a);
        First.IsEnabled = Second.IsEnabled = target is null or { Space: CoordSpace.Screen };
        FirstLabel.Text = a switch
        {
            KeyAction => Loc.Get("Editor.Vk"),
            WheelAction => Loc.Get("Editor.Amount"),
            MouseDeltaAction => "dX",
            _ => "X",
        };
        First.Text = (a switch
        {
            KeyAction k => k.Vk,
            WheelAction w => w.Delta,
            MouseDeltaAction d => d.Dx,
            _ => target!.X,
        }).ToString(Culture);
        var cursor = row.GameMode && a is MouseButtonAction;
        First.Visibility = FirstLabel.Visibility = cursor ? Visibility.Collapsed : Visibility.Visible;
        Second.Visibility = SecondLabel.Visibility = cursor || a is KeyAction or WheelAction ? Visibility.Collapsed : Visibility.Visible;
        SecondLabel.Text = a is MouseDeltaAction ? "dY" : "Y";
        Second.Text = (a is MouseDeltaAction delta ? delta.Dy : target?.Y ?? 0).ToString(Culture);
        ButtonChoice.Visibility = a is MouseButtonAction ? Visibility.Visible : Visibility.Collapsed;
        ButtonChoice.SelectedIndex = a is MouseButtonAction b ? (int)b.Button : 0;
        Flag.Visibility = a is KeyAction or MouseButtonAction or WheelAction ? Visibility.Visible : Visibility.Collapsed;
        Flag.Content = Loc.Get(a is WheelAction ? "Editor.Horizontal" : "Editor.Down");
        Flag.IsChecked = a is KeyAction { Down: true } or MouseButtonAction { Down: true } or WheelAction { Horizontal: true };
        Status.Text = Loc.Get("Editor.Hint");
    }

    private static MouseTarget? Target(MacroAction action) => action switch
    {
        MouseMoveAction m => m.Target,
        MouseButtonAction b => b.Target,
        _ => null,
    };

    private bool UpdateAction()
    {
        if (Timeline.SelectedItem is not Row row ||
            !decimal.TryParse(Delay.Text, NumberStyles.AllowDecimalPoint, Culture, out var ms) ||
            ms > long.MaxValue / 1000 || ms * 1000 != decimal.Truncate(ms * 1000) ||
            !int.TryParse(First.Text, NumberStyles.Integer, Culture, out int x) ||
            !int.TryParse(Second.Text, NumberStyles.Integer, Culture, out int y))
        {
            return Invalid();
        }

        bool flag = Flag.IsChecked == true;
        var target = Target(row.Action);
        if (target is not null && (x != target.X || y != target.Y))
        {
            var monitor = target.Monitor.Bounds.Contains(x, y) ? target.Monitor :
                Win32MonitorSource.Current().Monitors.FirstOrDefault(m => m.Bounds.Contains(x, y));
            if (monitor is null)
            {
                return Invalid();
            }

            target = MouseTarget.FromScreen(x, y, monitor);
        }

        MacroAction? action = row.Action switch
        {
            KeyAction k when x == k.Vk => new KeyAction(0, x, k.ScanCode, k.Extended, flag),
            KeyAction when x is >= 1 and <= 254 => new KeyAction(0, x, 0, false, flag),
            MouseButtonAction => new MouseButtonAction(0, (MouseButton)ButtonChoice.SelectedIndex, flag, target!),
            MouseMoveAction => new MouseMoveAction(0, target!),
            MouseDeltaAction => new MouseDeltaAction(0, x, y),
            WheelAction => new WheelAction(0, x, flag),
            _ => null,
        };
        return (action is not null && _edit.Change(Timeline.SelectedIndex, action, (long)(ms * 1000))) || Invalid();
    }

    private bool Invalid()
    {
        Status.Text = Loc.Get("Editor.Invalid");
        return false;
    }

    private void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (UpdateAction())
        {
            Refresh(Timeline.SelectedIndex);
        }
    }

    private void OnInsert(object sender, RoutedEventArgs e)
    {
        int index = Timeline.SelectedIndex + 1;
        if (index > 0 && !UpdateAction())
        {
            return;
        }

        var monitor = Win32MonitorSource.Current().Primary;
        var target = MouseTarget.FromScreen(monitor.Bounds.X + monitor.Bounds.Width / 2,
            monitor.Bounds.Y + monitor.Bounds.Height / 2, monitor);
        MacroAction action = Kind.SelectedIndex switch
        {
            0 => new KeyAction(0, 65, 0, false, true),
            1 => new MouseMoveAction(0, target),
            2 => new MouseButtonAction(0, MouseButton.Left, true, target),
            3 => new MouseDeltaAction(0, 0, 0),
            _ => new WheelAction(0, 120, false),
        };
        if (_edit.Insert(index, action, 0))
        {
            Refresh(index);
            Delay.Focus();
        }
        else
        {
            Status.Text = Loc.Get("State.MixedMoves");
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        int index = Timeline.SelectedIndex;
        if (index < 0)
        {
            return;
        }

        if (_edit.Delete(index))
        {
            Refresh(index);
        }
        else
        {
            Status.Text = Loc.Get("Editor.KeepDelta");
        }
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (UpdateAction())
        {
            if (_apply(_edit.Build()))
            {
                Close();
            }
            else
            {
                Status.Text = Loc.Get("Editor.Stale");
            }
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
