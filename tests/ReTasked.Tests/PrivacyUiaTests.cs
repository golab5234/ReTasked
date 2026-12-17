using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ReTasked.Core.Recording;
using ReTasked.Platform.Privacy;
using Xunit;

namespace ReTasked.Tests;

public sealed class PrivacyUiaTests
{
    [WpfFact]
    public async Task M1_018_Uia_worker_classifies_a_password_box_and_a_text_box()
    {
        using var watcher = new FocusWatcher();
        Assert.True(watcher.Start(TimeSpan.FromSeconds(5)), "UIA did not start");
        Assert.Equal(FocusWatcher.ConnectionTimeoutMs, watcher.ConnectionTimeout);
        Assert.Equal(FocusWatcher.TransactionTimeoutMs, watcher.TransactionTimeout);

        var password = new PasswordBox { Width = 240, Height = 60 };
        var text = new TextBox { Width = 240, Height = 60 };
        var panel = new StackPanel();
        panel.Children.Add(password);
        panel.Children.Add(text);
        var window = new Window
        {
            Content = panel,
            Topmost = true,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            ShowInTaskbar = false,
            SizeToContent = SizeToContent.WidthAndHeight,
            Left = 40,
            Top = 40,
        };
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var p = password.PointToScreen(new Point(password.ActualWidth / 2, password.ActualHeight / 2));
            var q = text.PointToScreen(new Point(text.ActualWidth / 2, text.ActualHeight / 2));
            Assert.Equal(FocusClass.Password, await watcher.ClassifyAtAsync((int)p.X, (int)p.Y));
            Assert.Equal(FocusClass.Normal, await watcher.ClassifyAtAsync((int)q.X, (int)q.Y));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public async Task M1_018_Uia_not_started_answers_unknown()
    {
        using var watcher = new FocusWatcher(); // never started: fail-closed
        Assert.Equal(FocusClass.Unknown, await watcher.ClassifyFocusedAsync());
    }
}
