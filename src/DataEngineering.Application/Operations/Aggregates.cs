using System.Globalization;
using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Connectors.Sql;
using DataEngineering.Connectors.SqlServer;

namespace DataEngineering.Application.Operations;

public sealed record AggGrainView(AggGrain Grain, AggGrainState State, string Table, PipelineDefinition? Pipeline, RunRecord? LastRun, string OpenPeriod, DateTime OpenFrom,
    DateTime NextFrom, DateTime NextTo, string FinalThroughLabel, string? ReadQuery = null);

public sealed record AggregateView(AggregateDefinition Definition, IReadOnlyList<AggGrainView> Grains, DateTime LocalNow, DateTimeOffset? NextRefresh);

/// <summary>
/// Rolling aggregates: one generated pipeline per grain reads the fact table, truncates its date to the period, groups and
/// writes a summary table (PeriodStart, PeriodEnd, Grain, group-by columns, measures, Status, RefreshedAt). Each refresh is a
/// date-range run: the source reads only the range (pushed down as WHERE on SQL Server and Oracle) and the destination replaces
/// only that range in one transaction. The range covers the open period (today, this week…) and periods that closed since the
/// last successful refresh, so a closed day is recomputed exactly once more after it ends, then stays final.
/// </summary>
public sealed class AggregateLayerService(IAggregateRepository repo, IPipelineRepository pipelinesRepo, IRunRepository runs, IRunLogStore logs, IConnectionRepository connections,
    Pipelines.PipelineAppService pipelines, DeploymentAppService deployments, ISettingsStore settings, Platform.ProjectService projects, AccessGuard guard, AuditWriter audit)
{
    public const string PeriodColumn = "PeriodStart";
    private static readonly Regex NameRx = new("^[A-Za-z][A-Za-z0-9_]{0,60}$");
    private static readonly string[] Reserved = [PeriodColumn, "PeriodEnd", "Grain", "Status", "RefreshedAt"];

    public async Task<IReadOnlyList<AggregateDefinition>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(a => scope.Sees(a.ProjectId)).ToList();
    }

    public async Task<AggregateView> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var a = await repo.GetAsync(id, ct);
        if (a is null || !(await projects.ScopeAsync(ct)).CanOpen(a.ProjectId)) throw new NotFoundException("The rolling aggregate no longer exists.");
        return await ViewAsync(a, DateTimeOffset.UtcNow, ct);
    }

    private async Task<AggregateView> ViewAsync(AggregateDefinition a, DateTimeOffset utcNow, CancellationToken ct)
    {
        var now = AggPeriods.LocalNow(a.TimeZone, utcNow);
        var grains = new List<AggGrainView>();
        var target = await connections.GetAsync(a.TargetConnectionId, ct);
        foreach (var st in a.State.OrderBy(s => s.Grain))
        {
            var (from, to, open) = AggPeriods.Range(st.Grain, a.WeekStart, now, st.FinalThrough, a.LatePeriods);
            var last = st.LastRunId is { } rid ? await runs.GetAsync(rid, ct) : null;
            grains.Add(new(st.Grain, st, TableName(a, st.Grain), await pipelinesRepo.GetAsync(st.PipelineId, ct), last, AggPeriods.Label(st.Grain, open), open, from, to,
                st.FinalThrough is { } f ? $"final up to {AggPeriods.Label(st.Grain, AggPeriods.Next(st.Grain, f, -1))}" : "not built yet", ReadQuery(a, st.Grain, open, target?.ConnectorKey)));
        }
        var lastQueued = a.State.Select(s => s.LastQueuedAt).Where(x => x is not null).DefaultIfEmpty(null).Min();
        return new(a, grains, now, a.Enabled ? (lastQueued ?? utcNow).AddMinutes(a.RefreshMinutes) : null);
    }

    private static string? ReadQuery(AggregateDefinition a, AggGrain grain, DateTime open, string? provider)
    {
        Func<string, string>? quote = provider switch
        {
            "sqlserver" => SqlServerTypes.Quote,
            "postgresql" => PostgresDialect.Instance.Quote,
            "mysql" => MySqlDialect.Instance.Quote,
            "oracle" => OracleDialect.Instance.Quote,
            _ => null
        };
        if (quote is null) return null;
        var schema = string.IsNullOrWhiteSpace(a.TargetSchema) ? "dbo" : a.TargetSchema.Trim();
        string DateLiteral(DateTime day) => provider == "sqlserver"
            ? $"CONVERT(date, '{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}', 112)"
            : $"DATE '{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}'";
        var from = DateLiteral(AggPeriods.Next(grain, open, -29));
        var to = DateLiteral(AggPeriods.Next(grain, open));
        try
        {
            var period = quote(PeriodColumn);
            return $"SELECT * FROM {quote(schema)}.{quote(TableName(a, grain))}\nWHERE {period} >= {from} AND {period} < {to}\nORDER BY {period};";
        }
        catch (ArgumentException)
        {
            // A legacy target may contain a name its current provider cannot quote.
            return null;
        }
    }
    public static string TableName(AggregateDefinition a, AggGrain g) => $"{a.TablePrefix}_{AggPeriods.TableSuffix(g)}";

    /// <summary>What decides the numbers: when it changes, the summary tables are rebuilt from scratch.</summary>
    private static string Signature(AggregateDefinition a) =>
        string.Join("|", a.SourceConnectionId, a.SourceObject, a.DateColumn, string.Join(",", a.GroupBy), string.Join(",", a.Measures.Select(m => $"{m.Function}:{m.Column}:{m.Name}")),
            a.WeekStart, a.TimeZone, a.TargetConnectionId, a.TargetSchema, a.TablePrefix);

    public async Task<AggregateDefinition> SaveAsync(AggregateDefinition input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        input.TablePrefix = input.TablePrefix.Trim();
        input.GroupBy = input.GroupBy.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        input.Grains = input.Grains.Distinct().Order().ToList();
        foreach (var m in input.Measures) { m.Name = m.Name.Trim(); m.Column = string.IsNullOrWhiteSpace(m.Column) ? null : m.Column.Trim(); }
        var errors = new List<string>();
        if (input.Name.Length is 0 or > 100) errors.Add("Give the aggregate a name.");
        if (!NameRx.IsMatch(input.TablePrefix)) errors.Add("The table prefix must start with a letter and use letters, digits or _ (e.g. Agg_Sales).");
        if (input.Grains.Count == 0) errors.Add("Choose at least one grain (day, week, month…).");
        if (input.Measures.Count == 0) errors.Add("Add at least one measure (e.g. SUM of the amount).");
        if (input.RefreshMinutes is < 5 or > 1440) errors.Add("Refresh every 5 to 1,440 minutes.");
        if (input.LatePeriods is < 0 or > 31) errors.Add("The late-data window is 0 to 31 periods.");
        if (!AggPeriods.ValidTimeZone(input.TimeZone)) errors.Add($"'{input.TimeZone}' is not a known time zone (use an IANA name such as Asia/Dubai).");
        foreach (var m in input.Measures)
        {
            if (!NameRx.IsMatch(m.Name)) errors.Add($"Measure name '{m.Name}' must start with a letter and use letters, digits or _.");
            if (m.Function != AggregateFunction.Count && m.Column is null) errors.Add($"Measure '{m.Name}': choose the column to {m.Function.ToString().ToUpperInvariant()}.");
        }
        foreach (var m in input.Measures.Where(m => m.Column is not null && input.GroupBy.Contains(m.Column, StringComparer.OrdinalIgnoreCase)))
            errors.Add($"{m.Column} is in Group by and is also a measure ({m.Function.ToString().ToUpperInvariant()}). Grouping by a value you add up gives one row per value; remove it from Group by.");
        var outNames = input.GroupBy.Concat(input.Measures.Select(m => m.Name)).ToList();
        foreach (var dup in outNames.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errors.Add($"'{dup.Key}' is used twice; give each measure its own name.");
        foreach (var r in outNames.Where(n => Reserved.Contains(n, StringComparer.OrdinalIgnoreCase))) errors.Add($"'{r}' is a column the summary table adds itself; rename it.");
        var target = await connections.GetAsync(input.TargetConnectionId, ct);
        if (target is null || !BackfillAppService.DatabaseTargets.Contains(target.ConnectorKey))
            errors.Add("Choose a database destination (SQL Server, PostgreSQL, MySQL or Oracle): each refresh replaces its date range in one transaction.");
        else if (!target.CanWrite) errors.Add($"'{target.Name}' is set up as a source only. Edit it in Data Sources and set 'Used as' to destination (or both).");
        if (errors.Count > 0) throw new ValidationException(errors);

        // The columns must exist in the source.
        var suggestions = await pipelines.SuggestColumnsAsync(input.SourceConnectionId, input.SourceObject, ct);
        ColumnMapping? Col(string name) => suggestions.Select(s => s.Mapping).FirstOrDefault(m => string.Equals(m.SourceName, name, StringComparison.OrdinalIgnoreCase));
        var date = Col(input.DateColumn);
        if (date is null) errors.Add($"'{input.DateColumn}' is not a column of {input.SourceObject}.");
        else if (date.TargetType.Type is not (CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset)) errors.Add($"'{input.DateColumn}' is {date.TargetType.Type}, not a date or date-time column.");
        foreach (var c in input.GroupBy.Concat(input.Measures.Where(m => m.Column is not null).Select(m => m.Column!)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (Col(c) is null) errors.Add($"'{c}' is not a column of {input.SourceObject}.");
        foreach (var m in input.Measures.Where(m => m.Function is AggregateFunction.Sum or AggregateFunction.Avg && m.Column is not null))
            if (Col(m.Column!) is { } mc && mc.TargetType.Type is not (CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double))
                errors.Add($"Measure '{m.Name}': {m.Column} is {mc.TargetType.Type}; {m.Function.ToString().ToUpperInvariant()} needs a number.");
        if (errors.Count > 0) throw new ValidationException(errors);

        var existing = await repo.GetAsync(input.Id, ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        if ((await repo.ListAsync(ct)).Any(a => a.Id != input.Id && a.TargetConnectionId == input.TargetConnectionId && string.Equals(a.TargetSchema, input.TargetSchema, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.TablePrefix, input.TablePrefix, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"Another rolling aggregate already writes {input.TablePrefix}_* tables in that destination.");

        if (existing is not null && existing.GulfCalendar != input.GulfCalendar && existing.TablePrefix == input.TablePrefix && existing.Grains.Contains(AggGrain.Day))
            throw new ValidationException("Gulf calendar columns change the daily table's columns. Also change the table prefix, so new tables are written (the old ones stay as they are).");
        var rebuild = existing is null || Signature(existing) != Signature(input);
        input.State = existing?.State ?? [];
        input.CreatedBy = existing?.CreatedBy ?? user.UserName;
        input.UpdatedBy = user.UserName;
        input.UpdatedAt = DateTimeOffset.UtcNow;

        // One generated pipeline per grain (created, updated, or disabled when its grain is dropped).
        foreach (var gone in input.State.Where(s => !input.Grains.Contains(s.Grain)).ToList())
        {
            if (await pipelinesRepo.GetAsync(gone.PipelineId, ct) is { } gp) { gp.IsDisabled = true; await pipelinesRepo.SaveAsync(gp, ct); }
            input.State.Remove(gone);
        }
        var mapping = suggestions.Select(s => s.Mapping).ToList();
        foreach (var g in input.Grains)
        {
            var st = input.State.FirstOrDefault(s => s.Grain == g);
            var def = Generate(input, g, mapping, st is null ? null : await pipelinesRepo.GetAsync(st.PipelineId, ct));
            var saved = await pipelines.SaveAsync(def, ct);
            if (st is null) { st = new AggGrainState { Grain = g }; input.State.Add(st); }
            st.PipelineId = saved.Pipeline.Id;
            if (rebuild) { st.FinalThrough = null; st.LastFrom = st.LastTo = null; }
            st.LastNote = await DeployGeneratedAsync(saved.Pipeline.Id, ct);
        }
        await repo.SaveAsync(input, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "aggregate.create" : "aggregate.update", input.Name,
            $"{string.Join(", ", input.Grains)} of {input.SourceObject} by {(input.GroupBy.Count == 0 ? "period only" : string.Join(", ", input.GroupBy))}, every {input.RefreshMinutes} min{(rebuild ? "; tables rebuilt on the next refresh" : "")}", ct: ct);
        return input;
    }

    /// <summary>The pipeline for one grain: map the needed columns, truncate the date to the period, group, add period columns.</summary>
    /// <summary>Calendar columns for the daily table, computed from the day (period start).</summary>
    public static IEnumerable<(string Name, string Column, string Expr, ColumnType Type)> GulfColumns() =>
    [
        ("Hijri year", "HijriYear", $"HIJRI_YEAR([{PeriodColumn}])", new(CanonicalType.Int32)),
        ("Hijri month", "HijriMonth", $"HIJRI_MONTH([{PeriodColumn}])", new(CanonicalType.Int32)),
        ("Hijri month name", "HijriMonthName", $"HIJRI_MONTH_NAME([{PeriodColumn}])", ColumnType.Text(20)),
        ("Ramadan", "IsRamadan", $"IS_RAMADAN([{PeriodColumn}])", new(CanonicalType.Boolean)),
        ("UAE holiday", "UaeHoliday", $"UAE_HOLIDAY_NAME([{PeriodColumn}])", ColumnType.Text(30)),
        ("UAE weekend", "IsUaeWeekend", $"IS_UAE_WEEKEND([{PeriodColumn}])", new(CanonicalType.Boolean)),
    ];

    public static PipelineDefinition Generate(AggregateDefinition a, AggGrain g, IReadOnlyList<ColumnMapping> source, PipelineDefinition? existing)
    {
        ColumnMapping Pick(string name, string target)
        {
            var m = source.First(x => string.Equals(x.SourceName, name, StringComparison.OrdinalIgnoreCase));
            return new ColumnMapping { SourceName = m.SourceName, SourceType = m.SourceType, SourceCanonical = m.SourceCanonical, SourceNullable = m.SourceNullable, SourceLength = m.SourceLength, TargetName = target, TargetType = m.TargetType, Nullable = true, Format = m.Format, Trim = m.Trim, OnError = OnConversionError.RejectRow };
        }
        var cols = new List<ColumnMapping> { Pick(a.DateColumn, PeriodColumn) };
        foreach (var c in a.GroupBy.Concat(a.Measures.Where(m => m.Column is not null).Select(m => m.Column!)).Distinct(StringComparer.OrdinalIgnoreCase))
            cols.Add(Pick(c, c));
        cols[0].OnError = OnConversionError.RejectRow;
        // The other source columns are listed as not loaded, so schema-drift checks know them and do not report them as new.
        foreach (var m in source.Where(m => !cols.Any(c => string.Equals(c.SourceName, m.SourceName, StringComparison.OrdinalIgnoreCase))))
            cols.Add(new ColumnMapping { SourceName = m.SourceName, SourceType = m.SourceType, SourceCanonical = m.SourceCanonical, SourceNullable = m.SourceNullable, SourceLength = m.SourceLength,
                                         TargetName = m.TargetName, TargetType = m.TargetType, Include = false });
        StepDefinition D(string name, string col, string expr, ColumnType t) => new() { Kind = StepKind.Derive, Name = name, OutputColumn = col, Expression = expr, OutputType = t };
        var steps = new List<StepDefinition>
        {
            new() { Kind = StepKind.Filter, Name = "Rows with a date", Expression = $"[{PeriodColumn}] IS NOT NULL" },
            D("Period start", PeriodColumn, $"DATE_TRUNC('{AggPeriods.TruncUnit(g, a.WeekStart)}', [{PeriodColumn}])", new(CanonicalType.Date)),
            new() { Kind = StepKind.Aggregate, Name = $"Aggregate per {g.ToString().ToLowerInvariant()}", Columns = [PeriodColumn, .. a.GroupBy],
                Aggregates = a.Measures.Select(m => new AggregateSpec(m.Name, m.Function, m.Column)).ToList() },
            D("Period end", "PeriodEnd", $"DATEADD('{AggPeriods.AddUnit(g)}', 1, [{PeriodColumn}])", new(CanonicalType.Date)),
            D("Grain", "Grain", $"'{g}'", ColumnType.Text(10)),
            D("Status", "Status", $"CASE WHEN PARAM('open_from') IS NULL THEN 'Unknown' WHEN [{PeriodColumn}] >= TO_DATE(PARAM('open_from')) THEN 'Open' ELSE 'Final' END", ColumnType.Text(10)),
            D("Refreshed at", "RefreshedAt", "TO_DATE(PARAM('refreshed_at'))", new(CanonicalType.DateTime)),
        };
        if (a.GulfCalendar && g == AggGrain.Day)
            steps.InsertRange(steps.FindIndex(x => x.OutputColumn == "Grain") + 1, GulfColumns().Select(x => D(x.Name, x.Column, x.Expr, x.Type)));
        var p = existing ?? new PipelineDefinition();
        p.Name = $"Rolling {AggPeriods.TableSuffix(g).ToLowerInvariant()}: {a.Name}";
        p.Description = $"Generated by rolling aggregate '{a.Name}'. {AggPeriods.TableSuffix(g)} summary of {a.SourceObject} by {a.DateColumn}" +
                        $"{(a.GroupBy.Count > 0 ? $" and {string.Join(", ", a.GroupBy)}" : "")}; Status = Open for the current period, Final once it has closed. Edit the aggregate, not this pipeline.";
        p.ProjectId = a.ProjectId;
        p.Source = new() { ConnectionId = a.SourceConnectionId, ObjectPath = a.SourceObject };
        p.Columns = cols;
        p.Steps = steps;
        p.Target = new() { ConnectionId = a.TargetConnectionId, Schema = string.IsNullOrWhiteSpace(a.TargetSchema) ? "dbo" : a.TargetSchema.Trim(), Table = TableName(a, g), WriteMode = WriteMode.Replace, CreateIfMissing = true, Reconcile = false };
        p.PartitionColumn = PeriodColumn;
        p.IsDisabled = !a.Enabled;
        return p;
    }

    /// <summary>
    /// Scheduled refreshes run deployed versions only, so a changed aggregate deploys its generated pipelines when the user may
    /// (or requests the deploy where a second person must approve). Returns a note when that could not happen.
    /// </summary>
    private async Task<string?> DeployGeneratedAsync(Guid pipelineId, CancellationToken ct)
    {
        var p = await pipelinesRepo.GetAsync(pipelineId, ct);
        if (p is null || p.DeployedVersion == p.CurrentVersion) return null;
        try
        {
            var (_, pending) = await deployments.RequestDeployAsync(pipelineId, p.CurrentVersion, "rolling aggregate definition saved", ct);
            return pending is null ? null : $"Version {p.CurrentVersion} waits for deploy approval (Deployments page); scheduled refreshes start once it is approved.";
        }
        catch (AccessDeniedException) { return $"Version {p.CurrentVersion} is not deployed: someone with Deploy permission must deploy it (Deployments page) before scheduled refreshes run."; }
        catch (ValidationException ex) { return ex.Message; }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var a = (await GetAsync(id, ct)).Definition;
        await projects.RequireEditAsync(a.ProjectId, ct);
        foreach (var st in a.State)
            if (await pipelinesRepo.GetAsync(st.PipelineId, ct) is { } p) { p.IsDisabled = true; await pipelinesRepo.SaveAsync(p, ct); }
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "aggregate.delete", a.Name, "generated pipelines disabled; summary tables left in place", ct: ct);
    }

    /// <summary>Queues a refresh of every grain now (skips grains whose previous refresh is still queued or running).</summary>
    public async Task<int> RefreshNowAsync(Guid id, bool rebuild = false, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var a = (await GetAsync(id, ct)).Definition;
        if (rebuild)
        {
            foreach (var st in a.State) st.FinalThrough = null;
            await audit.WriteAsync(user.UserName, "aggregate.rebuild", a.Name, "all periods are recomputed on this refresh", ct: ct);
        }
        return await QueueAsync(a, user.UserName, rebuild ? "Rolling aggregate rebuild" : "Rolling aggregate refresh (manual)", DateTimeOffset.UtcNow, ct);
    }

    /// <summary>Called by the scheduler every pass: queues the aggregates whose refresh interval has passed.</summary>
    public async Task<int> TickAsync(DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var queued = 0;
        foreach (var a in (await repo.ListAsync(ct)).Where(a => a.Enabled))
        {
            var last = a.State.Select(s => s.LastQueuedAt).Where(x => x is not null).DefaultIfEmpty(null).Min();
            if (last is not null && utcNow - last.Value < TimeSpan.FromMinutes(a.RefreshMinutes)) continue;
            queued += await QueueAsync(a, "scheduler", "Rolling aggregate refresh", utcNow, ct);
        }
        return queued;
    }

    private async Task<int> QueueAsync(AggregateDefinition a, string by, string trigger, DateTimeOffset utcNow, CancellationToken ct)
    {
        var now = AggPeriods.LocalNow(a.TimeZone, utcNow);
        var activeIds = (await runs.QueryAsync(RunQuery.Active, ct)).Select(r => r.PipelineId).ToHashSet();
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var n = 0;
        foreach (var st in a.State)
        {
            st.LastQueuedAt = utcNow;
            if (activeIds.Contains(st.PipelineId)) { st.LastNote = "The previous refresh is still queued or running; this one was skipped."; continue; }
            var p = await pipelinesRepo.GetAsync(st.PipelineId, ct);
            if (p is null) { st.LastNote = "The generated pipeline was deleted; save the aggregate again to recreate it."; continue; }
            var version = Pipelines.RunAppService.VersionToRun(p, env, scheduled: by == "scheduler", out var why);
            if (version is null) { st.LastNote = why; continue; }
            st.LastNote = null;
            var (from, to, open) = AggPeriods.Range(st.Grain, a.WeekStart, now, st.FinalThrough, a.LatePeriods);
            var run = new RunRecord
            {
                PipelineId = p.Id, PipelineName = p.Name, Version = version.Value, RequestedBy = by, MaxAttempts = 2, Pool = p.AgentPool.Trim(), QueuedAt = utcNow,
                Trigger = $"{trigger}: {AggPeriods.Label(st.Grain, from == AggPeriods.Beginning ? open : from)}{(from == AggPeriods.Beginning ? " (full history)" : from < open ? $" to {AggPeriods.Label(st.Grain, open)}" : "")}",
                AggregateId = a.Id, PartitionColumn = PeriodColumn, PartitionFrom = from, PartitionTo = to, MaxParallel = 1,
                Params = new()
                {
                    ["open_from"] = open.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    ["refreshed_at"] = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    ["grain"] = st.Grain.ToString(),
                },
            };
            await runs.SaveAsync(run, ct);
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info,
                $"Queued by {by}: {st.Grain} periods from {from:yyyy-MM-dd} up to {to:yyyy-MM-dd} ({a.TimeZone} time); the open period starts {open:yyyy-MM-dd HH:mm}.")], ct);
            st.LastRunId = run.Id; st.LastFrom = from; st.LastTo = to;
            n++;
        }
        await repo.SaveAsync(a, ct);
        return n;
    }

    /// <summary>A refresh run finished: on success, every period before the open one is final (and is not recomputed again).</summary>
    public static async Task OnRunFinishedAsync(IAggregateRepository repo, RunRecord run, RunStatus status, CancellationToken ct)
    {
        if (status != RunStatus.Succeeded || run.AggregateId is not { } id) return;
        var a = await repo.GetAsync(id, ct);
        var st = a?.State.FirstOrDefault(s => s.PipelineId == run.PipelineId);
        if (a is null || st is null) return;
        if (run.Params?.GetValueOrDefault("open_from") is { } o && DateTime.TryParse(o, CultureInfo.InvariantCulture, DateTimeStyles.None, out var open)
            && (st.FinalThrough is null || open >= st.FinalThrough || run.PartitionFrom == AggPeriods.Beginning))
            st.FinalThrough = open;
        st.LastSucceededAt = DateTimeOffset.UtcNow;
        st.LastRows = run.RowsWritten;
        await repo.SaveAsync(a, ct);
    }

    /// <summary>True when an object path names the given schema.table ("dbo.Sales", "[dbo].[Sales]", "Sales" for the default schema).</summary>
    public static bool SameTable(string objectPath, string schema, string table)
    {
        static string N(string x) => x.Trim().Trim('[', ']', '"', '`').ToLowerInvariant();
        string s, t;
        try { (s, t) = DataEngineering.Connectors.Abstractions.ConnectorExtensions.SplitObjectPath(objectPath); }
        catch (ArgumentException) { s = ""; t = objectPath; }
        if (N(t) != N(table)) return false;
        return s.Length == 0 || string.IsNullOrWhiteSpace(schema) || N(s) == N(schema);
    }

    /// <summary>
    /// A pipeline that writes the table an aggregate reads has finished. The periods it may have changed are no longer
    /// final, and the aggregate refreshes at the next scheduler tick (seconds), not at its usual interval:
    /// a backfill partition reopens from the partition start; a full reload (Replace/Recreate) rebuilds every period,
    /// because any past value may have changed; append, upsert and incremental loads rely on the late-data window.
    /// </summary>
    public static async Task OnSourceChangedAsync(IAggregateRepository repo, IRunLogStore logs, PipelineDefinition writer, RunRecord run, CancellationToken ct)
    {
        if (run.AggregateId is not null) return;
        DateTime? from = run.BackfillId is not null && run.PartitionFrom is { } pf ? pf
            : writer.Target.WriteMode is WriteMode.Replace or WriteMode.Recreate && run.PartitionFrom is null && writer.LoadMode == LoadMode.Full ? AggPeriods.Beginning
            : null;
        if (from is null) return;
        foreach (var a in (await repo.ListAsync(ct)).Where(a => a.Enabled && a.SourceConnectionId == writer.Target.ConnectionId && SameTable(a.SourceObject, writer.Target.Schema, writer.Target.Table)))
        {
            foreach (var st in a.State)
            {
                var start = from == AggPeriods.Beginning ? (DateTime?)null : AggPeriods.Start(st.Grain, a.WeekStart, from.Value);
                st.FinalThrough = start is null ? null : st.FinalThrough is { } f && f < start ? f : start;
                st.LastQueuedAt = null;   // due now: the scheduler queues it within seconds
                st.LastNote = $"Source {writer.Target.Table} changed (run {run.Id:N}); recomputing {(start is null ? "all periods" : $"from {start:yyyy-MM-dd}")}.";
            }
            await repo.SaveAsync(a, ct);
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info,
                $"Rolling aggregate '{a.Name}' reads this table: its periods {(from == AggPeriods.Beginning ? "are all" : $"from {from:yyyy-MM-dd} are")} recomputed in its next refresh, starting now.")], ct);
        }
    }
}
