using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

public sealed record PythonOptions(string Executable, IReadOnlyList<string> AllowedModules, int TimeoutSeconds, int MaxMemoryMb)
{
    public static string DefaultExecutable => OperatingSystem.IsWindows() ? "python" : "python3";
    public string Exe => string.IsNullOrWhiteSpace(Executable) ? DefaultExecutable : Executable.Trim();
}

/// <summary>Runs Python step code over the rows of a step (the engine calls it; tests can replace it).</summary>
public interface IPythonRunner
{
    Task<List<object?[]>> RunStepAsync(StepDefinition step, IReadOnlyList<FlowColumn> input, IReadOnlyList<object?[]> rows, IReadOnlyList<FlowColumn> output, CancellationToken ct);
}

public sealed record NotebookCellResult(string Stdout, string? Error, string? Text, IReadOnlyList<string>? Columns, IReadOnlyList<object?[]>? Rows, long? Total,
    IReadOnlyList<(string Name, string Dtype)>? Frame);

public sealed class PythonException(string message) : Exception(message);

/// <summary>
/// Starts the Python harness (embedded script) in a fresh process per call: the code is checked first (import allowlist,
/// no eval/exec/open/__import__, no double-underscore attributes), then runs with network refused, files limited to its
/// own work folder, a memory cap where the OS allows, and this side's time limit (the process is killed). Rows go in and
/// out as JSON Lines in a temporary folder that is deleted afterwards. The environment is reduced to PATH and the few
/// variables Windows needs.
/// </summary>
public sealed class PythonProcessRunner(PythonOptions options) : IPythonRunner
{
    private static readonly Lazy<string> Harness = new(() =>
    {
        using var s = typeof(PythonProcessRunner).Assembly.GetManifestResourceStream("PythonHarness.py") ?? throw new InvalidOperationException("The Python harness is missing from this build.");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    });

    /// <summary>Checks code (and library modules) without running it. Returns the problems found (empty when fine).</summary>
    public async Task<IReadOnlyList<string>> CheckAsync(string code, IReadOnlyDictionary<string, string>? library, CancellationToken ct)
    {
        var res = await RunAsync("check", new Dictionary<string, object?> { ["code"] = code, ["library"] = library ?? new Dictionary<string, string>() }, null, [], [], ct);
        using var doc = JsonDocument.Parse(res);
        return doc.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
    }

    public async Task<List<object?[]>> RunStepAsync(StepDefinition step, IReadOnlyList<FlowColumn> input, IReadOnlyList<object?[]> rows, IReadOnlyList<FlowColumn> output, CancellationToken ct)
    {
        var job = new Dictionary<string, object?>
        {
            ["code"] = step.Code ?? "", ["library"] = step.Library, ["pandas"] = step.UsePandas,
            ["outputs"] = output.Select(o => o.Name).ToList(),
        };
        var text = await RunAsync("step", job, null, input, rows, ct);
        var result = new List<object?[]>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            result.Add(doc.RootElement.EnumerateArray().Select(Plain).ToArray());
        }
        return result;
    }

    public async Task<IReadOnlyList<NotebookCellResult>> RunNotebookAsync(IReadOnlyList<string> cells, IReadOnlyDictionary<string, string>? library, bool usePandas,
        IReadOnlyList<FlowColumn> input, IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var text = await RunAsync("notebook", new Dictionary<string, object?> { ["cells"] = cells, ["library"] = library ?? new Dictionary<string, string>(), ["pandas"] = usePandas }, null, input, rows, ct);
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.TryGetProperty("errors", out var errs) && errs.GetArrayLength() > 0)
            throw new PythonException(string.Join("\n", errs.EnumerateArray().Select(e => e.GetString())));
        var list = new List<NotebookCellResult>();
        foreach (var c in doc.RootElement.GetProperty("cells").EnumerateArray())
        {
            string? textOut = null; List<string>? cols = null; List<object?[]>? data = null; long? total = null;
            if (c.GetProperty("result") is { ValueKind: JsonValueKind.Object } r)
            {
                if (r.GetProperty("type").GetString() == "table")
                {
                    cols = r.GetProperty("columns").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                    data = r.GetProperty("rows").EnumerateArray().Select(row => row.EnumerateArray().Select(Plain).ToArray()).ToList();
                    total = r.GetProperty("total").GetInt64();
                }
                else textOut = r.GetProperty("text").GetString();
            }
            List<(string, string)>? frame = c.GetProperty("frame") is { ValueKind: JsonValueKind.Array } f
                ? f.EnumerateArray().Select(x => (x.GetProperty("name").GetString() ?? "", x.GetProperty("dtype").GetString() ?? "")).ToList() : null;
            list.Add(new(c.GetProperty("stdout").GetString() ?? "", c.GetProperty("error").GetString(), textOut, cols, data, total, frame));
        }
        return list;
    }

    private static object? Plain(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.TryGetDecimal(out var d) ? d : (object)e.GetDouble(),
        JsonValueKind.String => e.GetString(),
        _ => e.GetRawText(),
    };

    private static object? Out(object? v, ColumnType t) => v switch
    {
        null => null,
        DateTime d => d.ToString(t.Type == CanonicalType.Date ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("O", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        double x when double.IsNaN(x) || double.IsInfinity(x) => null,
        byte[] b => Convert.ToBase64String(b),
        Guid g => g.ToString(),
        _ => v,
    };

    private async Task<string> RunAsync(string mode, Dictionary<string, object?> job, string? _, IReadOnlyList<FlowColumn> input, IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dataforge-python", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var harness = Path.Combine(dir, "harness.py");
            await File.WriteAllTextAsync(harness, Harness.Value, ct);
            var inputPath = Path.Combine(dir, "input.jsonl");
            if (mode != "check")
            {
                await using var w = new StreamWriter(inputPath, false, new UTF8Encoding(false));
                await w.WriteLineAsync(JsonSerializer.Serialize(new { columns = input.Select(c => new { name = c.Name, type = c.Type.Type.ToString() }) }));
                foreach (var r in rows)
                    await w.WriteLineAsync(JsonSerializer.Serialize(r.Select((v, i) => Out(v, input[i].Type)).ToArray()));
            }
            job["allowed"] = options.AllowedModules;
            job["memoryMb"] = options.MaxMemoryMb;
            job["workdir"] = dir;
            job["input"] = inputPath;
            var jobPath = Path.Combine(dir, "job.json");
            await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(job), ct);
            var resultPath = Path.Combine(dir, "result.out");

            var psi = new ProcessStartInfo(options.Exe) { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-I", harness, mode, jobPath, resultPath }) psi.ArgumentList.Add(a);
            var keep = new[] { "PATH", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "LANG", "LC_ALL", "PYTHONHOME" };
            foreach (var k in psi.Environment.Keys.ToList()) if (!keep.Contains(k, StringComparer.OrdinalIgnoreCase)) psi.Environment.Remove(k);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";

            Process proc;
            try { proc = Process.Start(psi) ?? throw new PythonException("Python did not start."); }
            catch (System.ComponentModel.Win32Exception)
            {
                throw new PythonException($"Python was not found ('{options.Exe}'). Install Python 3.10+ (with pandas) on this server, or set its path in Runtime Settings (agents: Agent:PythonPath).");
            }
            using (proc)
            {
                // Windows has no setrlimit: a job object caps memory and kills Python (and anything it started) with it.
                WindowsJob? job2;
                try { job2 = WindowsJob.Limit(proc, options.MaxMemoryMb); }
                catch (InvalidOperationException ex)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
                    throw new PythonException(ex.Message + " Python was stopped rather than run without a limit.");
                }
                using var jobHandle = job2;
                var stdout = proc.StandardOutput.ReadToEndAsync(ct);
                var stderr = proc.StandardError.ReadToEndAsync(ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, options.TimeoutSeconds)));
                try { await proc.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
                    if (ct.IsCancellationRequested) throw;
                    throw new PythonException($"The Python code ran longer than {options.TimeoutSeconds} s and was stopped.");
                }
                var err = (await stderr).Trim();
                await stdout;
                if (proc.ExitCode != 0 && jobHandle is not null && options.MaxMemoryMb > 0 && (err.Contains("MemoryError") || err.Length == 0))
                    throw new PythonException($"The Python code needed more than the {options.MaxMemoryMb:N0} MB memory limit and was stopped.{(err.Length > 0 ? " " + (err.Length > 500 ? err[^500..] : err) : "")}");
                if (proc.ExitCode != 0)
                    throw new PythonException(err.Length == 0 ? $"Python exited with code {proc.ExitCode}." : err.Length > 2000 ? err[^2000..] : err);
            }
            var result = File.Exists(resultPath) ? await File.ReadAllTextAsync(resultPath, ct) : "";
            if (mode != "check" && result.StartsWith("{\"ok\": false", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(result);
                throw new PythonException(string.Join("\n", doc.RootElement.GetProperty("errors").EnumerateArray().Select(e => e.GetString())));
            }
            return result;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp folder */ }
        }
    }
}
