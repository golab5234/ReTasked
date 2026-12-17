using System.Diagnostics;
using System.IO;
using System.Text;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Starts the real built app and dumps its UI Automation tree (control type, AutomationId, name) as text.</summary>
public class UiTreeDumpTests
{
    [Fact]
    public void M1_041_Ui_tree_of_the_running_app_has_named_bar_buttons()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ReTasked.exe");
        Assert.True(File.Exists(exe), "ReTasked.exe not found next to the tests");

        using var app = Application.Launch(new ProcessStartInfo(exe) { UseShellExecute = false });
        try
        {
            using var automation = new UIA3Automation();
            var window = FindBar(app, automation);
            Assert.NotNull(window);

            var dump = new StringBuilder();
            Dump(window, 0, dump);
            File.WriteAllText(Path.Combine(Repo.Artifacts("ui"), "main-window-tree.txt"), dump.ToString());

            foreach (var id in new[] { "OpenButton", "SaveButton", "RecordButton", "PlayButton", "LoopButton", "SpeedButton", "SettingsButton", "EditorButton", "AdvancedButton", "StateIndicator" })
            {
                var element = window.FindFirstDescendant(cf => cf.ByAutomationId(id));
                Assert.True(element is not null, id + " not found");
                Assert.False(string.IsNullOrWhiteSpace(element.Name), id + " has no accessible name");
            }

            // The no-activate tool window has no WindowPattern and no MainWindowHandle: close it like Alt+F4 does.
            ReTasked.Platform.Shell.BarNative.PostClose(window.Properties.NativeWindowHandle.Value);
            Assert.True(WaitForExit(app), "the app did not exit after its window was closed");
        }
        finally
        {
            if (!app.HasExited)
            {
                app.Kill();
            }
        }
    }

    /// <summary>The bar is a tool window (no taskbar button), which Process.MainWindowHandle does not report: found by process and id.</summary>
    private static Window? FindBar(Application app, UIA3Automation automation)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(15))
        {
            var found = automation.GetDesktop().FindFirstChild(cf => cf.ByProcessId(app.ProcessId).And(cf.ByAutomationId("MainWindow")));
            if (found is not null)
            {
                return found.AsWindow();
            }

            Thread.Sleep(200);
        }

        return null;
    }
    private static bool WaitForExit(Application app)
    {
        var sw = Stopwatch.StartNew();
        while (!app.HasExited && sw.Elapsed < TimeSpan.FromSeconds(10))
        {
            Thread.Sleep(100);
        }

        return app.HasExited;
    }

    private static void Dump(AutomationElement e, int depth, StringBuilder sb)
    {
        sb.Append(' ', depth * 2).Append(e.ControlType).Append(" id=").Append(e.Properties.AutomationId.ValueOrDefault)
            .Append(" name=").Append(e.Properties.Name.ValueOrDefault).Append('\n');
        if (depth < 12)
        {
            foreach (var child in e.FindAllChildren())
            {
                Dump(child, depth + 1, sb);
            }
        }
    }
}
