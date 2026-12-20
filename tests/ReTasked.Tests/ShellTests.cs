using System.Diagnostics;
using System.IO;
using System.Windows;
using ReTasked.Core.Model;
using ReTasked.Core.Storage;
using ReTasked.Diagnostics;
using ReTasked.Platform.Elevation;
using ReTasked.Shell;
using ReTasked.Storage;
using Xunit;

namespace ReTasked.Tests;

public sealed class ShellTests
{
    [Fact]
    public void M2_038_A_relative_path_reaches_the_first_instance_as_a_full_path()
    {
        var id = "ReTasked-test-" + Guid.NewGuid().ToString("N");
        using var first = new SingleInstance(id);
        string[]? got = null;
        using var arrived = new ManualResetEventSlim();
        first.Received += a =>
        {
            got = a;
            arrived.Set();
        };
        first.StartListening();

        // "ReTasked.exe macros\a.retask" typed in a console: the running copy has another working folder.
        using var second = new SingleInstance(id);
        Assert.True(second.SendToFirst([@"macros\a.retask", "--show"], TimeSpan.FromSeconds(3)));
        Assert.True(arrived.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        Assert.Equal([Path.GetFullPath(@"macros\a.retask"), "--show"], got!);
    }

    [Fact]
    public void M1_037_Second_instance_hands_its_file_to_the_first()
    {
        var id = "ReTasked-test-" + Guid.NewGuid().ToString("N");
        using var first = new SingleInstance(id);
        Assert.True(first.IsFirst);
        string[]? got = null;
        using var arrived = new ManualResetEventSlim();
        first.Received += a =>
        {
            got = a;
            arrived.Set();
        };
        first.StartListening();

        using var second = new SingleInstance(id);
        Assert.False(second.IsFirst);
        Assert.True(second.SendToFirst([@"C:\macros\a b.retask"], TimeSpan.FromSeconds(3)));
        Assert.True(arrived.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        Assert.Equal([@"C:\macros\a b.retask"], got!);
    }

    [Fact]
    public void M1_037_Without_a_first_instance_the_handoff_fails_quietly()
    {
        using var only = new SingleInstance("ReTasked-test-" + Guid.NewGuid().ToString("N"));
        Assert.True(only.IsFirst);
        Assert.False(only.SendToFirst(["x"], TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void M1_020_Toolbar_labels_default_to_visible_and_remember_the_choice()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-labels-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.True(AppSettings.Load(path).BarLabels);
            File.WriteAllText(path, """{"schemaVersion":1}""");
            var settings = AppSettings.Load(path);
            Assert.True(settings.BarLabels);
            settings.BarLabels = false;
            settings.Save(path);
            Assert.False(AppSettings.Load(path).BarLabels);
            settings.BarLabels = true;
            settings.Save(path);
            Assert.True(AppSettings.Load(path).BarLabels);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void M2_016_Mouse_mode_and_finished_introduction_persist()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-intro-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new AppSettings { MouseMode = "game", OnboardingDone = true }.Save(path);
            var again = AppSettings.Load(path);
            Assert.Equal(("game", true), (again.MouseMode, again.OnboardingDone));
            File.WriteAllText(path, "{\"mouseMode\":\"teleport\"}");
            var bad = AppSettings.Load(path);
            Assert.Equal(("auto", false), (bad.MouseMode, bad.OnboardingDone));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void M2_013_M2_006_Appearance_settings_round_trip_and_bad_values_fall_back()
    {
        var path = Path.Combine(Path.GetTempPath(), "retasked-appearance-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var s = new AppSettings { UiSize = "L", Theme = "dark", Language = "pl" };
            s.Save(path);
            var again = AppSettings.Load(path);
            Assert.Equal(("L", "dark", "pl"), (again.UiSize, again.Theme, again.Language));
            File.WriteAllText(path, "{\"uiSize\":\"XXL\",\"theme\":5,\"language\":\"de\"}");
            var bad = AppSettings.Load(path);
            Assert.Equal(("M", "system", "system"), (bad.UiSize, bad.Theme, bad.Language));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void M1_037_Corrupt_settings_are_kept_as_backup_and_defaults_used()
    {
        var dir = Path.Combine(Path.GetTempPath(), "retasked-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{ not json");
            var s = AppSettings.Load(path);
            Assert.True(s.RecoveredFromCorruption);
            Assert.False(s.FirstRecordingWarningShown);
            Assert.True(File.Exists(path + ".bak"));

            s.FirstRecordingWarningShown = true;
            s.ClicksOnly = true;
            Assert.True(s.CornerStop);
            s.CornerStop = false;
            s.Save(path);
            var again = AppSettings.Load(path);
            Assert.False(again.RecoveredFromCorruption);
            Assert.True(again.FirstRecordingWarningShown);
            Assert.True(again.ClicksOnly);
            Assert.False(again.CornerStop);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>The real helper executable (copied next to the tests) started unelevated with a wrong secret: the server
    /// rejects it and the helper exits on its own.</summary>
    [Fact]
    public void M1_017_Real_helper_with_a_wrong_secret_is_rejected_and_exits()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ReTasked.InputHelper.exe");
        Assert.True(File.Exists(exe));
        using var server = new HelperPipeServer(exe);
        var wrong = new byte[32];
        var args = new HelperArgs(server.PipeName, wrong, Environment.ProcessId, 0x5254, 0x7B, TimeSpan.FromMinutes(1));
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args.ToArgs())
        {
            psi.ArgumentList.Add(a);
        }

        using var helper = Process.Start(psi)!;
        try
        {
            Assert.Null(server.Accept(TimeSpan.FromSeconds(10)));
            Assert.Equal("wrong secret", server.RejectReason);
            Assert.True(helper.WaitForExit(10_000));
            Assert.NotEqual(0, helper.ExitCode);
        }
        finally
        {
            if (!helper.HasExited)
            {
                helper.Kill();
            }
        }
    }

    /// <summary>The same helper with the right secret connects at Identification level and exits when told to stop.</summary>
    [Fact]
    public void M1_017_Real_helper_with_the_right_secret_connects_and_stops()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "ReTasked.InputHelper.exe");
        using var server = new HelperPipeServer(exe);
        var args = new HelperArgs(server.PipeName, Convert.FromHexString(server.SecretHex), Environment.ProcessId, 0x5254, 0x7B, TimeSpan.FromMinutes(1));
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args.ToArgs())
        {
            psi.ArgumentList.Add(a);
        }

        using var helper = Process.Start(psi)!;
        try
        {
            var connection = server.Accept(TimeSpan.FromSeconds(10));
            Assert.True(connection is not null, server.RejectReason + (helper.WaitForExit(2000) ? $"; helper exit code {helper.ExitCode}" : "; helper still running"));
            Assert.Equal(1, connection.ClientImpersonationLevel());
            Assert.True(connection.Ping());
            connection.Dispose();
            Assert.True(helper.WaitForExit(10_000));
            Assert.Equal(0, helper.ExitCode);
        }
        finally
        {
            if (!helper.HasExited)
            {
                helper.Kill();
            }
        }
    }

    [Fact]
    public void M2_014_Library_search_filters_by_name_ignoring_case()
    {
        var now = DateTime.UtcNow;
        LibraryEntry[] all = [new("Alpha", "a", now, 1), new("beta test", "b", now, 1), new("Gamma", "c", now, 1)];
        Assert.Equal(3, Library.LibraryWindow.Filter(all, "  ").Count);
        Assert.Equal(["beta test"], Library.LibraryWindow.Filter(all, "TEST").Select(e => e.Name));
        Assert.Empty(Library.LibraryWindow.Filter(all, "zzz"));
    }
}
