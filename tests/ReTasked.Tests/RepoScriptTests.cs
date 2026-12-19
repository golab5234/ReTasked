using System.Diagnostics;
using System.IO;
using System.Text;
using Xunit;

namespace ReTasked.Tests;

/// <summary>Every tracked .ps1 must run in Windows PowerShell 5.1 and in Constrained Language Mode (Smart App Control turns CLM on
/// for unsigned scripts). Here: parsed by the 5.1 parser itself, ASCII only, no Add-Type, classes or [math] in the syntax tree,
/// and the read-only scripts really run in a session switched to CLM. CI adds PSScriptAnalyzer UseCompatibleSyntax 5.1
/// and runs verify.ps1 itself in a CLM session.</summary>
public class RepoScriptTests
{
    [Fact]
    public void M1_025_Tag_build_stops_at_an_attested_draft()
    {
        var workflow = File.ReadAllText(Repo.Source(".github/workflows/release.yml"));
        Assert.Contains("gh release create", workflow, StringComparison.Ordinal);
        Assert.Contains("--draft --verify-tag", workflow, StringComparison.Ordinal);
        Assert.Contains("actions/attest@", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("gh release edit", workflow, StringComparison.Ordinal);
        Assert.Contains("types: [published]", workflow, StringComparison.Ordinal);
        Assert.Contains("gh attestation verify", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void M2_007_Draft_recovery_requires_preview_like_any_other_file()
    {
        var startup = File.ReadAllText(Repo.Source("src/ReTasked/App.xaml.cs"));
        Assert.Contains("session.SetMacro(recovered, trusted: false)", startup, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_031_Refresh_guard_before_arming_playback()
    {
        var session = File.ReadAllText(Repo.Source("src/ReTasked/Input/MacroSession.cs"));
        var refresh = session.IndexOf("_session.Refresh()", StringComparison.Ordinal);
        Assert.True(refresh >= 0 && refresh < session.IndexOf("_poller.Arm(_stop)", StringComparison.Ordinal));
    }

    private const string ParseCheck = """
        param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Files)
        $bad = 0
        if ($PSVersionTable.PSVersion.Major -ne 5) { Write-Output ('not Windows PowerShell 5.1: ' + $PSVersionTable.PSVersion); $bad++ }
        foreach ($f in $Files) {
          $tokens = $null; $errors = $null
          $ast = [System.Management.Automation.Language.Parser]::ParseFile($f, [ref]$tokens, [ref]$errors)
          foreach ($e in $errors) { Write-Output ($f + ': ' + $e.Message); $bad++ }
          $hits = $ast.FindAll({ param($n)
            ($n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Add-Type') -or
            ($n -is [System.Management.Automation.Language.TypeDefinitionAst]) -or
            ($n -is [System.Management.Automation.Language.TypeExpressionAst] -and $n.TypeName.FullName -eq 'math') }, $true)
          foreach ($h in $hits) { Write-Output ($f + ': not allowed in Constrained Language Mode: ' + $h.Extent.Text); $bad++ }
        }
        exit $bad
        """;

    [Fact]
    public void M1_039_Every_repo_script_parses_in_PowerShell_5_1_is_ASCII_and_avoids_CLM_forbidden_constructs()
    {
        var scripts = TrackedScripts();
        Assert.NotEmpty(scripts);
        foreach (var s in scripts)
        {
            Assert.True(File.ReadAllBytes(s).All(b => b is < 0x80), s + " is not ASCII-only");
        }

        var checker = Path.Combine(Path.GetTempPath(), "retasked-parse-check-" + Environment.ProcessId + ".ps1");
        File.WriteAllText(checker, ParseCheck, Encoding.ASCII);
        try
        {
            var (code, output) = RunPowerShell(["-File", checker, .. scripts]);
            Assert.True(code == 0, output);
        }
        finally
        {
            File.Delete(checker);
        }
    }

    [Fact]
    public void M1_039_Read_only_scripts_run_in_Constrained_Language_Mode()
    {
        var (_, mode) = RunConstrained("$ExecutionContext.SessionState.LanguageMode");
        Assert.Equal("ConstrainedLanguage", mode.Trim());

        var (code, show) = RunConstrained("& " + Quote(Repo.Source("tools/features.ps1")) + " show M1-039");
        Assert.True(code == 0 && show.Contains("M1-039", StringComparison.Ordinal), show);
        AssertNoClmErrors(show);

        var (code2, next) = RunConstrained("& " + Quote(Repo.Source("tools/features.ps1")) + " next");
        Assert.True(code2 == 0, next);
        AssertNoClmErrors(next);

        var missingExe = Path.Combine(Path.GetTempPath(), "no-such-dir", "ReTasked.exe");
        var (code3, smoke) = RunConstrained("& " + Quote(Repo.Source("tools/smoke.ps1")) + " -Exe " + Quote(missingExe));
        Assert.True(code3 == 0 && smoke.Contains("skipped", StringComparison.Ordinal), smoke);
        AssertNoClmErrors(smoke);
    }

    private static string Quote(string path) => "'" + path.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static void AssertNoClmErrors(string output) =>
        Assert.False(
            output.Contains("Cannot invoke method", StringComparison.OrdinalIgnoreCase) || output.Contains("in this language mode", StringComparison.OrdinalIgnoreCase)
            || output.Contains("only core types", StringComparison.OrdinalIgnoreCase),
            output);

    private static List<string> TrackedScripts()
    {
        var (code, output) = Run("git", ["-C", Repo.Root, "ls-files", "*.ps1"]);
        Assert.True(code == 0, output);
        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => Path.Combine(Repo.Root, p.Replace('/', Path.DirectorySeparatorChar)))];
    }

    /// <summary>Switches the session to Constrained Language Mode first; scripts called from it run constrained too.</summary>
    private static (int Code, string Output) RunConstrained(string command) =>
        RunPowerShell(["-Command", "$ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'; " + command + "; exit $LASTEXITCODE"]);

    private static (int Code, string Output) RunPowerShell(string[] args) =>
        Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", .. args]);

    private static (int Code, string Output) Run(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Repo.Root };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync();
        var stdout = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            p.Kill();
            return (-1, "timeout: " + exe);
        }

        return (p.ExitCode, stdout + stderr.Result);
    }
}
