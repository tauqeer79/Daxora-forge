using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public sealed record PythonStatus(bool Available, string Message, IReadOnlyList<string>? Algorithms = null, string Missing = "")
{
    /// <summary>Python algorithms this server can run (scikit-learn ones always; XGBoost and LightGBM when installed).</summary>
    public IReadOnlyList<string> Usable => Algorithms ?? [];
}

/// <summary>
/// Optional AutoML engine: trains scikit-learn models in a separate Python process on rows Daxora ETL has already
/// encoded, and brings them back as portable trees, so saved models score in pipelines without Python.
/// Python and scikit-learn are only needed while training. Set DATAFORGE_PYTHON to choose the interpreter.
/// </summary>
public sealed class PythonEngine(string python, TimeSpan? timeout = null)
{
    public static string DefaultPath => Environment.GetEnvironmentVariable("DATAFORGE_PYTHON") is { Length: > 0 } p ? p : OperatingSystem.IsWindows() ? "python" : "python3";
    public string Python { get; } = python;
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(20);

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (PythonStatus S, DateTimeOffset At)> Probes = [];

    /// <summary>Whether Python with scikit-learn can be started (cached for 5 minutes).</summary>
    public PythonStatus Probe()
    {
        lock (Gate) if (Probes.TryGetValue(Python, out var c) && DateTimeOffset.UtcNow - c.At < TimeSpan.FromMinutes(5)) return c.S;
        PythonStatus s;
        try
        {
            var (code, stdout, stderr) = Exec(["--probe"], TimeSpan.FromSeconds(30));
            if (code == 0)
            {
                var v = JsonDocument.Parse(stdout.Trim()).RootElement;
                string? Ver(string k) => v.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                var algos = new List<string> { Intelligence.Algorithms.PyHistGB, Intelligence.Algorithms.PyRandomForest, Intelligence.Algorithms.PyExtraTrees };
                var extras = new List<string>(); var missing = new List<string>();
                if (Ver("xgboost") is { } xv) { algos.Add(Intelligence.Algorithms.PyXGBoost); extras.Add($"XGBoost {xv}"); } else missing.Add("xgboost");
                if (Ver("lightgbm") is { } lv) { algos.Add(Intelligence.Algorithms.PyLightGBM); extras.Add($"LightGBM {lv}"); } else missing.Add("lightgbm");
                s = new(true, $"Python {Ver("python")} with scikit-learn {Ver("sklearn")}{string.Concat(extras.Select(e => ", " + e))}", algos,
                    missing.Count == 0 ? "" : $"{Python} -m pip install {string.Join(" ", missing)}");
            }
            else s = new(false, stderr.Contains("No module named", StringComparison.Ordinal)
                ? $"Python was found ({Python}) but scikit-learn is missing. Install it with: {Python} -m pip install scikit-learn"
                : $"Python check failed: {Last(stderr)}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            s = new(false, $"Python was not found ('{Python}'). Install Python 3 and scikit-learn, or set DATAFORGE_PYTHON to the interpreter path.");
        }
        lock (Gate) Probes[Python] = (s, DateTimeOffset.UtcNow);
        return s;
    }

    public (ScoringModel Model, string Settings) Train(string algorithm, double[][] x, double[] y, ScoreTask task, int classes, int seed, bool tune)
    {
        var dir = Path.Combine(Path.GetTempPath(), "dataforge-py-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = x.Length == 0 ? 0 : x[0].Length;
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "x.bin"))))
                foreach (var r in x) foreach (var v in r) w.Write(v);
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "y.bin"))))
                foreach (var v in y) w.Write(v);
            File.WriteAllText(Path.Combine(dir, "spec.json"), JsonSerializer.Serialize(new
            {
                algorithm, rows = x.Length, cols = p, seed, tune, classes,
                task = task switch { ScoreTask.Regression => "regression", ScoreTask.BinaryClassification => "binary", _ => "multi" },
            }));
            var (code, _, stderr) = Exec([dir], _timeout);
            if (code != 0) throw new ArgumentException($"Python engine ({Algorithms.Label(algorithm)}) failed: {Last(stderr)}");
            var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "model.json"))).RootElement;
            var model = new ScoringModel
            {
                Algorithm = doc.GetProperty("Algorithm").GetString()!, Task = task,
                Outputs = doc.GetProperty("Outputs").GetInt32(), LearningRate = doc.GetProperty("LearningRate").GetDouble(),
                Init = doc.GetProperty("Init").EnumerateArray().Select(v => v.GetDouble()).ToArray(),
                Trees = doc.GetProperty("Trees").Deserialize<List<ScoreTree>>()!,
            };
            return (model, doc.GetProperty("Settings").GetString() ?? "");
        }
        finally { try { Directory.Delete(dir, true); } catch { /* temp clean-up is best effort */ } }
    }

    private (int Code, string Out, string Err) Exec(string[] args, TimeSpan timeout)
    {
        var script = Path.Combine(Path.GetTempPath(), $"dataforge_automl_engine_{ScriptHash.Value}.py");
        if (!File.Exists(script)) File.WriteAllBytes(script, ScriptBytes.Value);
        var psi = new ProcessStartInfo(Python) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(script);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Python.");
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeout))
        {
            try { proc.Kill(true); } catch { }
            throw new ArgumentException($"The Python engine took longer than {timeout.TotalMinutes:0} minutes and was stopped.");
        }
        return (proc.ExitCode, stdout.Result, stderr.Result);
    }

    private static readonly Lazy<byte[]> ScriptBytes = new(() =>
    {
        using var src = typeof(PythonEngine).Assembly.GetManifestResourceStream("automl_engine.py")!;
        using var ms = new MemoryStream(); src.CopyTo(ms); return ms.ToArray();
    });
    /// <summary>The temp copy is named by content hash, so an updated script is never shadowed by an old copy.</summary>
    private static readonly Lazy<string> ScriptHash = new(() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ScriptBytes.Value))[..12]);

    private static string Last(string s) => s.Trim().Split('\n').LastOrDefault()?.Trim() is { Length: > 0 } l ? l : "no details";
}
