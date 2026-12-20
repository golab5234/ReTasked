using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ReTasked.Tests;

/// <summary>Builds the test installer once (tools/build-installer.ps1 -TestNames: release publish + makensis with test registry names)
/// and shares it with the installer and PE inventory tests.</summary>
public sealed class ReleaseBuildFixture
{
    public ReleaseBuildFixture()
    {
        (Code, Output) = ReleaseTests.RunScript("tools/build-installer.ps1", ["-TestNames"], 900, constrained: true);
    }

    public int Code { get; }

    public string Output { get; }

    public string Setup { get; } = Repo.Source($"artifacts/release/ReTasked-{typeof(App).Assembly.GetName().Version!.ToString(3)}-setup-x64-TEST.exe");
}

public partial class ReleaseTests : IClassFixture<ReleaseBuildFixture>
{
    private readonly ReleaseBuildFixture _build;

    public ReleaseTests(ReleaseBuildFixture build) => _build = build;

    [Fact]
    public void M1_023_Installer_scripts_have_no_plugin_call_and_no_machine_wide_registry_or_folder()
    {
        var files = Directory.GetFiles(Repo.Source("installer"), "*.ns?", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            foreach (var raw in File.ReadAllLines(f))
            {
                var line = raw.Trim();
                if (line.StartsWith(';') || line.StartsWith('#'))
                {
                    continue;
                }

                Assert.False(PluginCall().IsMatch(line), f + ": plugin call: " + line);
                Assert.False(MachineWide().IsMatch(line), f + ": machine-wide target: " + line);
            }
        }

        var script = File.ReadAllText(Repo.Source("installer/ReTasked.nsi"));
        Assert.Contains("RequestExecutionLevel user", script, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_023_Silent_install_writes_only_HKCU_and_the_install_folder_and_uninstall_removes_only_our_entries()
    {
        Assert.True(_build.Code == 0, "build-installer failed:" + Environment.NewLine + _build.Output);
        var (code, output) = RunScript("tools/installer-test.ps1", ["-Setup", _build.Setup], 300, constrained: true);
        Assert.True(code == 0, output);
    }

    [Fact]
    public void M1_023_Slim_installer_uses_the_desktop_runtime_and_a_single_helper()
    {
        Assert.True(_build.Code == 0, _build.Output);
        var dir = Repo.Source("artifacts/slim-test");
        var (code, log) = RunScript("tools/build-installer.ps1", ["-Slim", "-TestNames", "-OutDir", dir], 600, constrained: true);
        Assert.True(code == 0, log);
        var app = Path.Combine(dir, "app");
        var config = File.ReadAllText(Path.Combine(app, "ReTasked.runtimeconfig.json"));
        Assert.Contains("\"frameworks\"", config, StringComparison.Ordinal);
        Assert.Contains("Microsoft.WindowsDesktop.App", config, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(app, "coreclr.dll")));
        var helper = Assert.Single(Directory.GetFiles(app, "ReTasked.InputHelper.*"));
        Assert.Equal("ReTasked.InputHelper.exe", Path.GetFileName(helper));
        Assert.True(new FileInfo(helper).Length < new FileInfo(Repo.Source("artifacts/release/app/ReTasked.InputHelper.exe")).Length);
        var setup = Path.Combine(dir, $"ReTasked-{typeof(App).Assembly.GetName().Version!.ToString(3)}-slim-setup-x64-TEST.exe");
        Assert.True(File.Exists(setup), setup);
        var (install, output) = RunScript("tools/installer-test.ps1", ["-Setup", setup, "-Smoke"], 300, constrained: true);
        Assert.True(install == 0, output);
    }

    [Fact]
    public void M1_023_Signed_route_builds_a_pass_1_uninstaller_and_a_pass_2_installer_that_packs_it()
    {
        Assert.True(_build.Code == 0, "build-installer failed:" + Environment.NewLine + _build.Output);
        var dir = Path.Combine(Path.GetTempPath(), "retasked-twopass-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            var uninst = Path.Combine(dir, "uninstall.exe");
            var (c1, o1) = RunScript("tools/build-installer.ps1", ["-TestNames", "-SkipPublish", "-AppDir", Repo.Source("artifacts/release/app"), "-OutDir", Path.Combine(dir, "p1"), "-ExportUninst", uninst], 300, constrained: true);
            Assert.True(c1 == 0 && File.Exists(uninst), o1);
            var (c2, o2) = RunScript("tools/build-installer.ps1", ["-TestNames", "-SkipPublish", "-AppDir", Repo.Source("artifacts/release/app"), "-OutDir", Path.Combine(dir, "p2"), "-ImportUninst", uninst], 300, constrained: true);
            Assert.True(c2 == 0, o2);
            var setup2 = Directory.GetFiles(Path.Combine(dir, "p2"), "*-setup-x64-TEST.exe").Single();
            Assert.True(new FileInfo(setup2).Length > new FileInfo(uninst).Length, "pass 2 installer should contain the uninstaller");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void M1_024_Every_unsigned_PE_file_of_the_release_is_on_the_allow_list()
    {
        Assert.True(_build.Code == 0, "build-installer failed:" + Environment.NewLine + _build.Output);
        var app = Repo.Source("artifacts/release/app");
        var setup = _build.Setup;
        Assert.True(File.Exists(setup), setup);
        var (code, output) = RunScript("tools/pe-inventory.ps1", ["-Path", app], 300, constrained: true);
        Assert.True(code == 0, output);
        Assert.Contains("PE files", output, StringComparison.Ordinal);
        var (code2, output2) = RunScript("tools/pe-inventory.ps1", ["-Path", setup], 120, constrained: true);
        Assert.True(code2 == 0, output2);
    }

    [Fact]
    public void M1_024_An_unlisted_unsigned_PE_file_fails_the_inventory_and_a_listed_name_passes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "retasked-pe-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            var dll = typeof(ReleaseTests).Assembly.Location;
            File.Copy(dll, Path.Combine(dir, "Rogue.Native.dll"));
            var (code, output) = RunScript("tools/pe-inventory.ps1", ["-Path", dir], 120, constrained: true);
            Assert.Equal(1, code);
            Assert.Contains("Rogue.Native.dll", output, StringComparison.Ordinal);

            File.Delete(Path.Combine(dir, "Rogue.Native.dll"));
            File.Copy(dll, Path.Combine(dir, "ReTasked.Core.dll"));
            var (code2, output2) = RunScript("tools/pe-inventory.ps1", ["-Path", dir], 120, constrained: true);
            Assert.True(code2 == 0, output2);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void M1_025_Checksums_are_written_verified_and_a_changed_file_is_caught()
    {
        var dir = Path.Combine(Path.GetTempPath(), "retasked-sums-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "ReTasked-9.9.9-setup-x64.exe"), "installer");
            File.WriteAllText(Path.Combine(dir, "ReTasked-9.9.9-portable-x64.zip"), "zip");
            var (c1, o1) = RunScript("tools/release-assets.ps1", ["-Dir", dir, "-Write"], 60, constrained: true);
            Assert.True(c1 == 0, o1);
            var sums = File.ReadAllLines(Path.Combine(dir, "SHA256SUMS"));
            Assert.Equal(2, sums.Length);
            Assert.Matches(@"^[0-9a-f]{64}  ReTasked-9\.9\.9-setup-x64\.exe$", sums[0]);
            var (c2, o2) = RunScript("tools/release-assets.ps1", ["-Dir", dir, "-Verify"], 60, constrained: true);
            Assert.True(c2 == 0, o2);
            File.WriteAllText(Path.Combine(dir, "ReTasked-9.9.9-portable-x64.zip"), "tampered");
            var (c3, o3) = RunScript("tools/release-assets.ps1", ["-Dir", dir, "-Verify"], 60, constrained: true);
            Assert.Equal(1, c3);
            Assert.Contains("hash mismatch", o3, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void M1_025_Release_notes_come_from_the_CHANGELOG_section_with_the_signature_status_and_a_missing_section_fails()
    {
        var file = Path.Combine(Path.GetTempPath(), "retasked-notes-" + Environment.ProcessId + ".md");
        try
        {
            var (c1, o1) = RunScript("tools/release-notes.ps1", ["-Version", "0.1.0", "-Out", file], 60, constrained: true);
            Assert.True(c1 == 0, o1);
            var text = File.ReadAllText(file);
            Assert.Contains("UNSIGNED", text, StringComparison.Ordinal);
            Assert.Contains("### Added", text, StringComparison.Ordinal);
            var (c2, _) = RunScript("tools/release-notes.ps1", ["-Version", "9.9.9", "-Out", file], 60, constrained: true);
            Assert.Equal(1, c2);
        }
        finally
        {
            File.Delete(file);
        }
    }

    internal static (int Code, string Output) RunScript(string script, string[] args, int timeoutSec, bool constrained)
    {
        var quoted = string.Join(' ', args.Select(a => a.StartsWith('-') ? a : "'" + a.Replace("'", "''", StringComparison.Ordinal) + "'"));
        var prefix = constrained ? "$ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'; " : string.Empty;
        var command = prefix + "& '" + Repo.Source(script).Replace("'", "''", StringComparison.Ordinal) + "' " + quoted + "; exit $LASTEXITCODE";
        var psi = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Repo.Root };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync();
        var stdout = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromSeconds(timeoutSec)))
        {
            p.Kill(entireProcessTree: true);
            return (-1, "timeout after " + timeoutSec + " s: " + script);
        }

        p.WaitForExit();
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    [GeneratedRegex(@"\w+::\w+")]
    private static partial Regex PluginCall();

    [GeneratedRegex(@"HKLM|HKEY_LOCAL_MACHINE|SHCTX|\$PROGRAMFILES|\$COMMONFILES|\$WINDIR|\$SYSDIR|SetShellVarContext\s+all", RegexOptions.IgnoreCase)]
    private static partial Regex MachineWide();
}
