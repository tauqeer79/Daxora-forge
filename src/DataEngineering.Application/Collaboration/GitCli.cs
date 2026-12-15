using System.Diagnostics;
using System.Text;

namespace DataEngineering.Application.Collaboration;

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs the git command line (Git for Windows or git on Linux). Credentials go in through the environment only.</summary>
public interface IGitCli
{
    Task<GitResult> RunAsync(string workDir, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env, CancellationToken ct);
}

public sealed class GitCli : IGitCli
{
    public static string Executable { get; set; } = "git";

    public async Task<GitResult> RunAsync(string workDir, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Executable) { WorkingDirectory = workDir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "never";
        psi.Environment["LC_ALL"] = "C";
        foreach (var (k, v) in env) psi.Environment[k] = v;
        Process p;
        try { p = Process.Start(psi) ?? throw new InvalidOperationException("git did not start."); }
        catch (System.ComponentModel.Win32Exception) { throw new ValidationException("Git is not installed on this server. Install Git (Git for Windows) and make sure 'git' is on the PATH."); }
        using (p)
        {
            var o = p.StandardOutput.ReadToEndAsync(ct);
            var e = p.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new ValidationException("Git did not finish within 3 minutes (is the remote reachable?)."); }
            return new(p.ExitCode, await o, await e);
        }
    }
}
