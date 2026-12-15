using System.Collections.Concurrent;
using System.Globalization;
using DataEngineering.Domain;
using DataEngineering.Transformations;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Code;

/// <summary>
/// Notebooks: SQL, Python and note cells over a sample of one dataset. Read only: the sample is read through the
/// connector (sensitive columns masked for users without access) and nothing is written anywhere. SQL cells each query
/// the sample (SELECT … FROM input, run by the pipeline engine); Python cells share one namespace in which df starts as
/// the sample, and run in the guarded Python process. A SQL or Python cell can be added to a pipeline as a step.
/// </summary>
public sealed class NotebookService(INotebookRepository repo, Pipelines.PipelineAppService pipelines, Governance.SensitiveDataService sensitive,
    CodeLibraryService library, Platform.ProjectService projects, ISettingsStore settings, AccessGuard guard, AuditWriter audit)
{
    public const int MaxSample = 50_000;
    public const int ShownRows = 100;
    private static readonly ConcurrentDictionary<string, (DateTime At, List<FlowColumn> Cols, List<object?[]> Rows)> Samples = new();

    public async Task<IReadOnlyList<Notebook>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(n => scope.Sees(n.ProjectId)).ToList();
    }

    public async Task<Notebook> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var n = await repo.GetAsync(id, ct);
        if (n is null || !(await projects.ScopeAsync(ct)).CanOpen(n.ProjectId)) throw new NotFoundException("The notebook no longer exists.");
        return n;
    }

    public async Task<Notebook> SaveAsync(Notebook input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        if (input.Name.Length is 0 or > 120) throw new ValidationException("Give the notebook a name (up to 120 characters).");
        if (input.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(input.ObjectPath)) throw new ValidationException("Choose the dataset the notebook reads.");
        input.SampleRows = Math.Clamp(input.SampleRows, 10, MaxSample);
        if (input.Cells.Count > 200) throw new ValidationException("A notebook can have at most 200 cells.");
        if (input.Cells.Any(c => c.Kind == NotebookCellKind.Python) && !PythonPolicy.MayAuthor((await settings.GetAsync(ct)).Python, user)
            && !PythonPolicy.Unchanged(input.Cells, (await repo.GetAsync(input.Id, ct))?.Cells))
            throw new ValidationException(PythonPolicy.Refusal);
        if (input.Cells.Any(c => c.Source.Length > 100_000)) throw new ValidationException("A cell is longer than 100,000 characters.");
        var existing = await repo.GetAsync(input.Id, ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        input.CreatedBy = existing?.CreatedBy ?? user.UserName;
        input.CreatedAt = existing?.CreatedAt ?? DateTimeOffset.UtcNow;
        input.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveAsync(input, ct);
        if (existing is null) await audit.WriteAsync(user.UserName, "notebook.create", input.Name, $"{input.ObjectPath}", ct: ct);
        return input;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var n = await GetAsync(id, ct);
        await projects.RequireEditAsync(n.ProjectId, ct);
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "notebook.delete", n.Name, ct: ct);
    }

    /// <summary>The sample as typed columns and rows (masked for the current user), cached for 5 minutes per user.</summary>
    public async Task<(List<FlowColumn> Cols, List<object?[]> Rows)> SampleAsync(Notebook n, bool refresh = false, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var key = $"{TenantContext.Current}|{user.Id:N}|{n.ConnectionId:N}|{n.ObjectPath}|{n.SampleRows}";
        if (!refresh && Samples.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(5)) return (hit.Cols, hit.Rows);
        var raw = await pipelines.ReadApprovedAsync(n.ConnectionId, n.ObjectPath, null, Math.Clamp(n.SampleRows, 10, MaxSample), ct);
        var (data, _) = await sensitive.ApplyAsync(n.ConnectionId, n.ObjectPath, raw, ct);
        var cols = new List<FlowColumn>();
        var rows = data.Rows.Select(r => (object?[])r.Clone()).ToList();
        for (var i = 0; i < data.Columns.Count; i++)
        {
            var c = data.Columns[i];
            var type = c.IsTyped ? c.Type : TypeInference.FromSamples(c.Name, rows.Select(r => r[i]).Take(2000).ToList()) is var inf ? inf.Type : ColumnType.Text();
            string? format = c.IsTyped ? null : TypeInference.FromSamples(c.Name, rows.Select(r => r[i]).Take(2000).ToList()).Format;
            foreach (var r in rows)
                r[i] = r[i] is string s && s.Contains('•') ? s   // masked values stay text
                    : ValueConverter.TryConvert(r[i], type, format, true, out var v, out _) ? v : null;
            if (rows.Any(r => r[i] is string s && s.Contains('•'))) type = ColumnType.Text();
            cols.Add(new FlowColumn(c.Name, type, true, [$"{n.ObjectPath}.{c.Name}"], []));
        }
        Samples[key] = (DateTime.UtcNow, cols, rows);
        if (Samples.Count > 32) foreach (var old in Samples.OrderBy(x => x.Value.At).Take(8)) Samples.TryRemove(old.Key, out _);
        return (cols, rows);
    }

    /// <summary>Runs one cell (Python: every Python cell up to it, sharing df) or all cells, stores the outputs and saves.</summary>
    public async Task<Notebook> RunAsync(Guid id, Guid? cellId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var n = await GetAsync(id, ct);
        // Running stores the outputs in the notebook, so it is a change: Editor or Owner in the notebook's project.
        await projects.RequireEditAsync(n.ProjectId, ct);
        var (cols, rows) = await SampleAsync(n, false, ct);
        var target = cellId is null ? null : n.Cells.FirstOrDefault(c => c.Id == cellId) ?? throw new NotFoundException("The cell no longer exists.");
        var toRun = target is null ? n.Cells.Where(c => c.Kind != NotebookCellKind.Note).ToList() : [target];

        foreach (var c in toRun.Where(c => c.Kind == NotebookCellKind.Sql)) await RunSqlAsync(c, cols, rows, ct);

        var pyTargets = toRun.Where(c => c.Kind == NotebookCellKind.Python).ToList();
        if (pyTargets.Count > 0)
        {
            var py = (await settings.GetAsync(ct)).Python;
            var lastIndex = n.Cells.IndexOf(pyTargets[^1]);
            var chain = n.Cells.Take(lastIndex + 1).Where(c => c.Kind == NotebookCellKind.Python).ToList();
            if (!py.Enabled)
                foreach (var c in pyTargets) SetError(c, "Python is turned off. An administrator can turn it on in Runtime Settings.");
            else
            {
                try
                {
                    var libs = await library.ResolveAsync(string.Join("\n", chain.Select(c => c.Source)), n.ProjectId, ct);
                    var runner = new PythonProcessRunner(new PythonOptions(py.Executable, py.AllowedModules, py.TimeoutSeconds, py.MaxMemoryMb));
                    var results = await runner.RunNotebookAsync(chain.Select(c => c.Source).ToList(), libs, true, cols, rows, ct);
                    for (var i = 0; i < chain.Count; i++)
                    {
                        var c = chain[i];
                        if (i >= results.Count) { SetError(c, "Not run: an earlier Python cell failed."); continue; }
                        var r = results[i];
                        c.Error = r.Error;
                        c.Output = string.Join("\n", new[] { r.Stdout.TrimEnd(), r.Text }.Where(x => !string.IsNullOrEmpty(x)));
                        c.Columns = r.Columns?.ToList() ?? [];
                        c.Rows = r.Rows?.Select(x => x.Select(Show).ToList()).ToList() ?? [];
                        c.Total = r.Total;
                        c.Frame = r.Frame?.Select(f => $"{f.Name}|{f.Dtype}").ToList() ?? [];
                        c.RanAt = DateTimeOffset.UtcNow;
                    }
                }
                catch (Exception ex) when (ex is PythonException or ValidationException)
                {
                    foreach (var c in pyTargets) SetError(c, ex is ValidationException v ? string.Join(" ", v.Errors) : ex.Message);
                }
            }
        }
        n.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveAsync(n, ct);
        return n;
    }

    private static void SetError(NotebookCell c, string error)
    {
        c.Error = error; c.Output = null; c.Columns = []; c.Rows = []; c.Total = null; c.RanAt = DateTimeOffset.UtcNow;
    }

    private static async Task RunSqlAsync(NotebookCell c, List<FlowColumn> cols, List<object?[]> rows, CancellationToken ct)
    {
        try
        {
            var step = new StepDefinition { Kind = StepKind.Sql, Name = "cell", Expression = c.Source };
            var flow = SchemaFlow.Analyze(cols, [step], o => o.ObjectPath);
            if (!flow.Ok) { SetError(c, string.Join(" ", flow.Errors)); return; }
            var engine = new StepEngine(cols, [step], new NoOtherSources(), new EvalContext());
            var output = new List<object?[]>();
            await foreach (var r in engine.Run(ToAsync(rows), _ => { }, ct)) output.Add(r);
            c.Error = null;
            c.Output = null;
            c.Columns = engine.Output.Select(x => x.Name).ToList();
            c.Rows = output.Take(ShownRows).Select(r => r.Select(Show).ToList()).ToList();
            c.Total = output.Count;
            c.Frame = engine.Output.Select(x => $"{x.Name}|{x.Type}").ToList();
            c.RanAt = DateTimeOffset.UtcNow;
        }
        catch (Exception ex) when (ex is SqlStepException or RunFailedException or ExpressionException) { SetError(c, ex.Message); }
    }

    private static async IAsyncEnumerable<object?[]> ToAsync(List<object?[]> rows)
    {
        foreach (var r in rows) yield return (object?[])r.Clone();
        await Task.CompletedTask;
    }

    private static string? Show(object? v) => v switch
    {
        null => null,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##########", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    /// <summary>Adds a SQL or Python cell to the end of a pipeline as a step (Python: wrapped in transform(df), outputs from the cell's last run).</summary>
    public async Task<PipelineDefinition> AddToPipelineAsync(Guid notebookId, Guid cellId, Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var n = await GetAsync(notebookId, ct);
        var c = n.Cells.FirstOrDefault(x => x.Id == cellId) ?? throw new NotFoundException("The cell no longer exists.");
        var p = await pipelines.GetAsync(pipelineId, ct);
        // Source column names in the cell become the pipeline's mapped names (Price (AED) → Price_AED).
        var renames = p.Columns.Where(m => m.Include && m.SourceName != m.TargetName.Trim()).ToDictionary(m => m.SourceName, m => m.TargetName.Trim());
        StepDefinition step;
        if (c.Kind == NotebookCellKind.Sql)
            step = new StepDefinition { Kind = StepKind.Sql, Name = $"SQL from {n.Name}", Expression = RenameColumns(c.Source.Trim(), renames, sql: true) };
        else if (c.Kind == NotebookCellKind.Python)
        {
            if (c.Frame.Count == 0) throw new ValidationException("Run the cell first, so its output columns are known.");
            // The pipeline keeps its own (mapped) columns; the step declares only the columns the cell created.
            var (sampleCols, _) = await SampleAsync(n, false, ct);
            var created = c.Frame.Select(f => f.Split('|')).Where(a => !sampleCols.Any(s => s.Name.Equals(a[0], StringComparison.OrdinalIgnoreCase))).ToList();
            var body = string.Join("\n", RenameColumns(c.Source, renames, sql: false).Replace("\r", "").Split('\n').Select(l => l.Length == 0 ? "" : "    " + l));
            step = new StepDefinition
            {
                Kind = StepKind.Python, Name = $"Python from {n.Name}", KeepInput = true, UsePandas = true,
                Code = $"# From notebook '{n.Name}'. df holds the rows arriving at this step.\ndef transform(df):\n{body}\n    return df\n",
                Outputs = created.Select(a => new ConvertSpec(renames.GetValueOrDefault(a[0], a[0]), FromDtype(a.Length > 1 ? a[1] : ""))).ToList(),
            };
        }
        else throw new ValidationException("Only SQL and Python cells can become steps.");
        p.Steps.Add(step);
        var saved = await pipelines.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, "notebook.to-step", p.Name, $"{c.Kind} cell of '{n.Name}' added as step {p.Steps.Count}", ct: ct);
        return saved.Pipeline;
    }

    /// <summary>Replaces column names in code: SQL [name], "name" and bare names; Python 'name' and "name" string literals.</summary>
    public static string RenameColumns(string code, IReadOnlyDictionary<string, string> renames, bool sql)
    {
        foreach (var (from, to) in renames.OrderByDescending(r => r.Key.Length))
        {
            if (sql)
            {
                code = code.Replace($"[{from}]", $"[{to}]").Replace($"\"{from}\"", $"[{to}]");
                if (System.Text.RegularExpressions.Regex.IsMatch(from, "^[A-Za-z_][A-Za-z0-9_]*$"))
                    code = System.Text.RegularExpressions.Regex.Replace(code, $@"(?<![\w\[""'.]){System.Text.RegularExpressions.Regex.Escape(from)}(?![\w\]""'])", to);
            }
            else code = code.Replace($"'{from}'", $"'{to}'").Replace($"\"{from}\"", $"\"{to}\"");
        }
        return code;
    }

    /// <summary>pandas dtype (or a ColumnType from a SQL cell) to the declared output type.</summary>
    public static ColumnType FromDtype(string dtype)
    {
        var d = dtype.ToLowerInvariant();
        if (d.StartsWith("int") || d.StartsWith("uint")) return new(CanonicalType.Int64);
        if (d.StartsWith("float")) return new(CanonicalType.Double);
        if (d.StartsWith("bool")) return new(CanonicalType.Boolean);
        if (d.StartsWith("datetime")) return new(CanonicalType.DateTime);
        foreach (var t in Enum.GetValues<CanonicalType>())
            if (d.StartsWith(t.ToString().ToLowerInvariant())) return new(t);
        return ColumnType.Text();
    }

    private sealed class NoOtherSources : IOtherSourceReader
    {
        public async IAsyncEnumerable<object?[]> ReadAsync(OtherSource source, IReadOnlyList<ForeignColumn> columns, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            throw new RunFailedException("Notebook SQL cells read only the notebook's dataset; joins need a Lookup step in a pipeline.");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
    }
}
