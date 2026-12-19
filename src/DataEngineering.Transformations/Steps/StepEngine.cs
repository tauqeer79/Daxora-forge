using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;

namespace DataEngineering.Transformations.Steps;

/// <summary>Supplies rows of another object (lookup and union steps), converted to the given column types.</summary>
public interface IOtherSourceReader
{
    IAsyncEnumerable<object?[]> ReadAsync(OtherSource source, IReadOnlyList<ForeignColumn> columns, CancellationToken ct);
}

public sealed class StepStats
{
    public string Step { get; init; } = "";
    public long In;
    public long Out;
    public long Rejected;
    public string Note = "";
    /// <summary>Most rows this step held in memory at once (blocking steps and lookup tables); 0 for streaming steps.</summary>
    public long Held;
    /// <summary>Time spent producing this step's rows, including everything upstream of it (Stopwatch ticks).</summary>
    public long InclusiveTicks;
    /// <summary>Time spent in this step alone: its inclusive time minus that of the stream feeding it. Set by StepChain.</summary>
    public double Seconds;
}

/// <summary>
/// Executes the steps as a chain of async row streams. Row-wise steps stream; Sort, Aggregate, Pivot,
/// Deduplicate-keep-last and lookup tables hold rows in memory up to SchemaFlow.MaxBlockingRows.
/// </summary>
public sealed class StepEngine
{
    private readonly List<(StepDefinition Step, IReadOnlyList<FlowColumn> In, IReadOnlyList<FlowColumn> Out, StepStats Stats)> _plan = [];
    private readonly IOtherSourceReader _others;
    private readonly EvalContext _ctx;
    private readonly IAiEnricher? _ai;
    private readonly IPythonRunner? _python;

    public StepEngine(IReadOnlyList<FlowColumn> input, IReadOnlyList<StepDefinition> steps, IOtherSourceReader others, EvalContext ctx, IAiEnricher? ai = null, IPythonRunner? python = null)
    {
        _others = others;
        _ctx = ctx;
        _ai = ai;
        _python = python;
        var flow = SchemaFlow.Analyze(input, steps, o => o.ObjectPath);
        if (!flow.Ok) throw new RunFailedException("Invalid steps: " + string.Join(" ", flow.Errors));
        var current = input;
        foreach (var s in flow.Steps.Where(x => x.Step.Enabled))
        {
            if (s.Inner is { } inner)
            {
                // A SQL step runs as the steps it was translated into.
                foreach (var x in inner.Where(x => x.Step.Enabled))
                {
                    _plan.Add((x.Step, current, x.Output, new StepStats { Step = $"{s.Index}.{x.Index} {x.Step.Name}" }));
                    current = x.Output;
                }
                current = s.Output;
                continue;
            }
            _plan.Add((s.Step, current, s.Output, new StepStats { Step = $"{s.Index}. {(string.IsNullOrWhiteSpace(s.Step.Name) ? s.Step.Kind.ToString() : s.Step.Name)}" }));
            current = s.Output;
        }
        Output = current;
    }

    public IReadOnlyList<FlowColumn> Output { get; }
    public IEnumerable<StepStats> Stats => _plan.Select(p => p.Stats);
    /// <summary>One entry per Score step that ran: distributions of its inputs and predictions (for drift monitoring).</summary>
    public List<ModelScoreStats> ModelScores { get; } = [];

    public IAsyncEnumerable<object?[]> Run(IAsyncEnumerable<object?[]> source, Action<RowRejection> reject, CancellationToken ct)
    {
        var stream = TraceFailures ? Blame(source, SourceLabel, ct) : source;
        foreach (var (step, inCols, outCols, stats) in _plan)
        {
            IAsyncEnumerable<object?[]> applied;
            try { applied = Apply(step, inCols, outCols, stats, stream, reject, ct); }
            catch (Exception ex) { Mark(ex, stats.Step); throw; }
            stream = Timed(TraceFailures ? Blame(applied, stats.Step, ct) : applied, stats, ct);
        }
        return stream;
    }

    /// <summary>Record which step a failure came from (<see cref="FailedStep"/>). Off for runs: it adds a layer per step and row.</summary>
    public bool TraceFailures { get; init; }

    /// <summary>What <see cref="FailedStep"/> returns when reading the source failed, before any step.</summary>
    public const string SourceLabel = "source";
    private const string BlameKey = "daxora.step";

    /// <summary>
    /// The step (its <see cref="StepStats.Step"/> label) whose own code threw, or <see cref="SourceLabel"/>. Each step marks an
    /// exception only if nothing upstream marked it first, so a failure is never blamed on a step that merely passed it on.
    /// </summary>
    public static string? FailedStep(Exception ex) => ex.Data[BlameKey] as string;

    private static void Mark(Exception ex, string step)
    {
        try { if (!ex.Data.Contains(BlameKey)) ex.Data[BlameKey] = step; } catch (ArgumentException) { /* read-only Data: leave unattributed */ }
    }

    private static async IAsyncEnumerable<object?[]> Blame(IAsyncEnumerable<object?[]> input, string step, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var e = input.GetAsyncEnumerator(ct);
        while (true)
        {
            bool more;
            try { more = await e.MoveNextAsync(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Mark(ex, step); throw; }
            if (!more) yield break;
            yield return e.Current;
        }
    }

    private IAsyncEnumerable<object?[]> Apply(StepDefinition s, IReadOnlyList<FlowColumn> inCols, IReadOnlyList<FlowColumn> outCols, StepStats st,
        IAsyncEnumerable<object?[]> input, Action<RowRejection> reject, CancellationToken ct)
    {
        int Ix(string name) => inCols.ToList().FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        var schema = inCols.Select(c => new ExprColumn(c.Name, c.Type)).ToList();

        switch (s.Kind)
        {
            case StepKind.Forecast:
                var plan=s.Forecast!;
                return ForecastRows(input,st,plan,Ix(plan.Date),plan.Measure==null?-1:Ix(plan.Measure),ct);
            case StepKind.CalendarDimension:
                return CalendarDimension.Generate(input,st,s.Columns.Select(Ix).ToArray(),ct);
            case StepKind.DimensionMember:
                return DimensionMembers(input,st,s.Columns.Select(Ix).ToArray(),inCols.Count,s.PreserveKeyText,ct);
            case StepKind.AiEnrich:
            {
                if (_ai is null) throw new RunFailedException($"Step '{s.Name}' needs the LLM, but no LLM is configured (Admin › LLM Settings).");
                Func<object?[], string> textOf;
                if (s.AiTask == AiTask.Prompt)
                {
                    var map = AiEnrichProtocol.Placeholders(s.PromptTemplate).ToDictionary(c => c, Ix, StringComparer.OrdinalIgnoreCase);
                    textOf = r => AiEnrichProtocol.Render(s.PromptTemplate!, c => map.TryGetValue(c, out var i) && i >= 0 ? r[i] : null);
                }
                else
                {
                    var ix = Ix(s.Columns[0]);
                    textOf = r => r[ix]?.ToString()?.Trim() ?? "";
                }
                return Enrich(input, st, s, textOf, reject, ct);
            }
            case StepKind.Filter:
            {
                var e = Expression.Compile(s.Expression!, schema);
                return Where(input, st, r => CompiledExpression.IsTrue(e.Evaluate(r, _ctx)), ct);
            }
            case StepKind.Rule:
            {
                var e = Expression.Compile(s.Expression!, schema);
                return Where(input, st, r =>
                {
                    if (CompiledExpression.IsTrue(e.Evaluate(r, _ctx))) return true;
                    if (s.RuleAction == OnConversionError.FailRun) throw new RunFailedException($"Business rule '{s.Name}' failed: {s.Expression}");
                    st.Rejected++;
                    reject(new RowRejection(0, s.Name.Length > 0 ? s.Name : "rule", $"business rule not met: {s.Expression}"));
                    return false;
                }, ct);
            }
            case StepKind.Derive:
            {
                var e = Expression.Compile(s.Expression!, schema);
                var replace = Ix(s.OutputColumn!.Trim());
                var outType = s.OutputType;
                return Map(input, st, r =>
                {
                    var v = e.Evaluate(r, _ctx);
                    if (outType is not null && v is not null && !ValueConverter.TryConvert(v, outType, null, false, out v, out _)) v = null;
                    v = Clr(v, outCols[replace >= 0 ? replace : outCols.Count - 1].Type);
                    if (replace >= 0) { var copy = (object?[])r.Clone(); copy[replace] = v; return copy; }
                    var o = new object?[r.Length + 1];
                    Array.Copy(r, o, r.Length);
                    o[^1] = v;
                    return o;
                }, ct);
            }
            case StepKind.Select:
            {
                var idx = s.Columns.Select(Ix).ToArray();
                return Map(input, st, r => idx.Select(i => r[i]).ToArray(), ct);
            }
            case StepKind.Rename:
                return Map(input, st, r => r, ct);
            case StepKind.Convert:
            {
                var specs = s.Converts.Select(c => (Index: Ix(c.Column), c.Type, c.Format, c.Column)).ToArray();
                return Where(input, st, r =>
                {
                    foreach (var (i, t, f, name) in specs)
                    {
                        if (!ValueConverter.TryConvert(r[i], t, f, true, out var v, out var err))
                        {
                            st.Rejected++;
                            reject(new RowRejection(0, name, err!));
                            return false;
                        }
                        r[i] = v;
                    }
                    return true;
                }, ct);
            }
            case StepKind.Clean:
            {
                var idx = s.Columns.Select(Ix).ToArray();
                return Map(input, st, r =>
                {
                    foreach (var i in idx)
                    {
                        if (r[i] is not string v) continue;
                        if (s.CleanOptions.Count > 0) { var c = CleanOps.Apply(v, s.CleanOptions); if (c is null) { r[i] = null; continue; } v = c; }
                        if (s.Trim) v = v.Trim();
                        if (!string.IsNullOrEmpty(s.Find)) v = v.Replace(s.Find, s.ReplaceWith ?? "");
                        v = s.Case switch { TextCase.Upper => v.ToUpperInvariant(), TextCase.Lower => v.ToLowerInvariant(), TextCase.Title => CleanOps.Title(v), _ => v };
                        r[i] = v;
                    }
                    return r;
                }, ct);
            }
            case StepKind.NullHandling:
            {
                var idx = s.Columns.Select(Ix).ToArray();
                if (s.NullAction == NullAction.DropRow)
                    return Where(input, st, r => idx.All(i => r[i] is not null), ct);
                var replacements = idx.Select(i => ValueConverter.TryConvert(s.NullValue ?? "", inCols[i].Type, null, true, out var v, out _) ? v : null).ToArray();
                return Map(input, st, r =>
                {
                    for (var k = 0; k < idx.Length; k++) if (r[idx[k]] is null) r[idx[k]] = replacements[k];
                    return r;
                }, ct);
            }
            case StepKind.Split:
            {
                var i = Ix(s.Columns[0]);
                var n = s.OutputColumns.Count;
                return Map(input, st, r =>
                {
                    var parts = r[i] is null ? [] : Values.Text(r[i]!).Split(s.Delimiter!);
                    var o = new object?[r.Length + n];
                    Array.Copy(r, o, r.Length);
                    for (var k = 0; k < n; k++) o[r.Length + k] = k < parts.Length ? parts[k].Trim() : null;
                    return o;
                }, ct);
            }
            case StepKind.Merge:
            {
                var idx = s.Columns.Select(Ix).ToArray();
                return Map(input, st, r =>
                {
                    var o = new object?[r.Length + 1];
                    Array.Copy(r, o, r.Length);
                    var parts = idx.Where(i => r[i] is not null).Select(i => Values.Text(Expression.Normalize(r[i])!)).ToList();
                    o[^1] = parts.Count == 0 ? null : string.Join(s.Delimiter ?? "", parts);
                    return o;
                }, ct);
            }
            case StepKind.Window:
                return WindowRows(input, st, s.Columns.Select(Ix).ToArray(), s.SortKeys.Select(k => (Ix(k.Column), k.Descending)).ToArray(),
                    s.Windows.Select(w => (w, string.IsNullOrEmpty(w.Column) ? -1 : Ix(w.Column))).ToArray(), outCols.Skip(inCols.Count).ToList(), ct);
            case StepKind.Limit:
                return TakeRows(input, st, s.Limit ?? 0, ct);
            case StepKind.Area:
            {
                var areas = GeoAreas.Parse(s.AreaGeoJson ?? "");
                int la = Ix(s.Columns[0]), lo = Ix(s.Columns[1]);
                var props = s.AreaProperties.ToArray();
                var start = inCols.Count;
                long found = 0;
                return Map(input, st, r =>
                {
                    var o = new object?[r.Length + props.Length];
                    Array.Copy(r, o, r.Length);
                    double lat = ToDouble(r[la]), lon = ToDouble(r[lo]);
                    if (Geo.Valid(lat, lon) && areas.Find(lat, lon) is { } z)
                    {
                        found++;
                        for (var k = 0; k < props.Length; k++) o[start + k] = z.Properties.GetValueOrDefault(props[k]);
                    }
                    st.Note = $"{areas.Zones.Count:N0} zones; {found:N0} point(s) inside a zone";
                    return o;
                }, ct);
            }
            case StepKind.Score:
                return ScoreRows(input, st, s, inCols, outCols, ct);
            case StepKind.Python:
                if (_python is null) throw new RunFailedException("This pipeline has a Python step, but Python steps are turned off (Runtime Settings) or Python is not available here.");
                return PythonRows(input, st, s, inCols, outCols, reject, ct);
            case StepKind.Deduplicate when s.Fuzzy:
                return FuzzyDedup(input, st, s.Columns.Select(Ix).ToArray(), s.FuzzyThreshold, s.FuzzyMark, s.KeepLast, ct);
            case StepKind.Deduplicate:
                return Dedup(input, st, s.Columns.Count == 0 ? Enumerable.Range(0, inCols.Count).ToArray() : s.Columns.Select(Ix).ToArray(), s.KeepLast, ct);
            case StepKind.Sort:
                return SortRows(input, st, s.SortKeys.Select(k => (Ix(k.Column), k.Descending)).ToArray(), ct);
            case StepKind.Aggregate:
                if(s.Aggregates.Any(a=>a.Function==AggregateFunction.Calculated))
                    throw new InvalidOperationException("Calculated measures require PostgreSQL in-database execution.");
                return AggregateRows(input, st, s.Columns.Select(Ix).ToArray(),
                    s.Aggregates.Select(a => (a.Function, string.IsNullOrEmpty(a.Column) ? -1 : Ix(a.Column))).ToArray(), outCols, s.PreserveKeyText, ct);
            case StepKind.Lookup:
                return LookupRows(input, st, s, s.Keys.Select(k => Ix(k.Left)).ToArray(), outCols.Skip(inCols.Count).ToList(), s.IsAsOf() ? Ix(s.AsOfLeft!) : -1, ct);
            case StepKind.Union:
                return UnionRows(input, st, s, inCols, ct);
            case StepKind.Unpivot:
            {
                var values = s.Columns.Select(Ix).ToHashSet();
                var keep = Enumerable.Range(0, inCols.Count).Where(i => !values.Contains(i)).ToArray();
                var valueCols = s.Columns.Select(c => (Index: Ix(c), Name: inCols[Ix(c)].Name)).ToArray();
                var valueType = outCols[^1].Type;
                return Expand(input, st, r => valueCols.Select(v =>
                {
                    var o = new object?[keep.Length + 2];
                    for (var k = 0; k < keep.Length; k++) o[k] = r[keep[k]];
                    o[keep.Length] = v.Name;
                    o[keep.Length + 1] = valueType.Type == CanonicalType.String && r[v.Index] is { } x ? Values.Text(Expression.Normalize(x)!) : r[v.Index];
                    return o;
                }), ct);
            }
            case StepKind.Pivot:
                return PivotRows(input, st, s, s.Columns.Select(Ix).ToArray(), Ix(s.PivotColumn!), Ix(s.ValueColumn!), outCols, ct);
        }
        throw new RunFailedException($"Step kind {s.Kind} is not supported by this runtime.");
    }

    private static async IAsyncEnumerable<object?[]> ForecastRows(IAsyncEnumerable<object?[]> input,
        StepStats st,ForecastPlan plan,int date,int value,[EnumeratorCancellation] CancellationToken ct)
    {
        var rows=new List<object?[]>();
        await foreach(var row in input.WithCancellation(ct))
        {
            st.In++;
            Guard(st,rows.Count+1,"Forecast");
            if(rows.Count>=100000) throw new RunFailedException("Forecast from a period summary for more than 100,000 rows.");
            rows.Add(value<0?[row[date]]:[row[date],row[value]]);
        }
        var frame=Intelligence.Frame.FromRows(value<0?[plan.Date]:[plan.Date,plan.Measure!],rows);
        if(frame.Columns.Any(c=>c.Unparsed>0 || Enumerable.Range(0,c.Count).Any(c.IsMissing)))
            throw new RunFailedException("Resolve missing or invalid forecast dates and measures before publication.");
        var grain=Enum.Parse<Intelligence.TimeGrain>(plan.Grain);
        var series=Intelligence.Stats.Series(frame,plan.Date,plan.Measure,Enum.Parse<Intelligence.Agg>(plan.Aggregation),grain);
        var result=Intelligence.Forecasting.Run(series,grain,plan.Horizon,plan.Season);
        foreach(var point in result.Forecast)
        {
            ct.ThrowIfCancellationRequested();
            if(!double.IsFinite(point.Value) || !double.IsFinite(point.Low) || !double.IsFinite(point.High))
                throw new RunFailedException("Forecast produced a non-finite estimate.");
            st.Out++;
            yield return [point.Period,point.Value,point.Low,point.High,Intelligence.Forecasting.Label(result.Method),
                plan.Measure??"Rows",plan.Grain,plan.Aggregation];
        }
    }

    // ---------------------------------------------------------------- stream helpers

    /// <summary>Scores each row with the step's portable model and counts inputs and predictions per training bin.</summary>
    private IAsyncEnumerable<object?[]> ScoreRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, IReadOnlyList<FlowColumn> inCols,
        IReadOnlyList<FlowColumn> outCols, CancellationToken ct)
    {
        var m = s.Model!;
        var ix = m.Features.Select(f => f.Input).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(c => c, c => inCols.ToList().FindIndex(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
        var stats = new ModelScoreStats { ModelId = m.ModelId, Model = m.Label };
        var monitored = m.Baseline.Select(b => (B: b, I: inCols.ToList().FindIndex(x => string.Equals(x.Name, b.Column, StringComparison.OrdinalIgnoreCase)), C: new long[b.Bins]))
            .Where(t => t.I >= 0).ToList();
        foreach (var t in monitored) stats.Inputs[t.B.Column] = t.C;
        if (m.PredictionBaseline is { } pb) stats.Prediction = new long[pb.Bins];
        lock (ModelScores) ModelScores.Add(stats);
        var add = outCols.Count - inCols.Count;
        var sum = 0.0;
        return Map(input, st, r =>
        {
            var p = m.Predict(m.Encode(c => r[ix[c]]));
            var o = new object?[r.Length + add];
            Array.Copy(r, o, r.Length);
            var k = r.Length;
            switch (m.Task)
            {
                case ScoreTask.Regression: o[k++] = p[0]; break;
                case ScoreTask.BinaryClassification: o[k++] = m.Classes[p[1] >= 0.5 ? 1 : 0]; o[k++] = p[1]; break;
                default:
                    o[k++] = m.Classes[Array.IndexOf(p, p.Max())];
                    foreach (var v in p) o[k++] = v;
                    break;
            }
            o[k] = m.Label;
            stats.Rows++;
            foreach (var t in monitored) t.C[t.B.Bin(r[t.I])]++;
            var head = ScoringModel.Headline(m.Task, p);
            sum += head;
            stats.PredictionMean = sum / stats.Rows;
            if (m.PredictionBaseline is { } b) stats.Prediction[b.Bin(head)]++;
            return o;
        }, ct);
    }

    /// <summary>Holds the rows (up to the blocking limit), runs transform(df) once, and converts each returned value to its declared type.</summary>
    private async IAsyncEnumerable<object?[]> PythonRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, IReadOnlyList<FlowColumn> inCols,
        IReadOnlyList<FlowColumn> outCols, Action<RowRejection> reject, [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = new List<object?[]>();
        await foreach (var r in input.WithCancellation(ct)) { st.In++; rows.Add(r); Guard(st, rows.Count, "Python step"); }
        List<object?[]> result;
        try { result = await _python!.RunStepAsync(s, inCols, rows, outCols, ct); }
        catch (PythonException ex) { throw new RunFailedException($"Python step '{(string.IsNullOrWhiteSpace(s.Name) ? "Python" : s.Name)}': {ex.Message}"); }
        foreach (var r in result)
        {
            var o = new object?[outCols.Count];
            string? problem = null;
            for (var i = 0; i < outCols.Count && problem is null; i++)
            {
                var v = i < r.Length ? r[i] : null;
                if (v is long or decimal or double && outCols[i].Type.Type == CanonicalType.String) v = Convert.ToString(v, CultureInfo.InvariantCulture);
                if (!ValueConverter.TryConvert(v, outCols[i].Type, null, false, out var converted, out var error)) problem = $"{outCols[i].Name}: {error}";
                o[i] = converted;
            }
            if (problem is not null) { st.Rejected++; reject(new RowRejection(0, s.Name.Length > 0 ? s.Name : "Python", problem)); continue; }
            st.Out++;
            yield return o;
        }
    }

    private static async IAsyncEnumerable<object?[]> TakeRows(IAsyncEnumerable<object?[]> input, StepStats st, int limit, [EnumeratorCancellation] CancellationToken ct)
    {
        if (limit <= 0) yield break;
        var n = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            st.Out++;
            yield return r;
            if (++n >= limit) yield break;
        }
    }

    /// <summary>
    /// Batches rows, asks the model once per distinct text (cached for the whole run), appends validated values.
    /// Empty texts get empty outputs without a model call.
    /// </summary>
    private async IAsyncEnumerable<object?[]> Enrich(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, Func<object?[], string> textOf,
        Action<RowRejection> reject, [EnumeratorCancellation] CancellationToken ct)
    {
        var cache = new Dictionary<string, AiAnswer?>(StringComparer.Ordinal);
        var batch = new List<object?[]>(AiEnrichProtocol.BatchSize * 4);
        long calls = 0, failed = 0;
        var extra = AiEnrichProtocol.OutputColumns(s).Count;

        async Task<List<object?[]>> Flush()
        {
            var size = AiEnrichProtocol.BatchFor(s);
            var pending = batch.Select(textOf).Where(t => t.Trim().Length > 0 && !cache.ContainsKey(t)).Distinct().ToList();
            for (var i = 0; i < pending.Count; i += size)
            {
                var chunk = pending.Skip(i).Take(size).ToList();
                var answers = await _ai!.EnrichAsync(s, chunk, ct);
                calls++;
                for (var k = 0; k < chunk.Count; k++) cache[chunk[k]] = answers.ElementAtOrDefault(k);
            }
            var outRows = new List<object?[]>(batch.Count);
            foreach (var r in batch)
            {
                var text = textOf(r);
                var answer = text.Trim().Length == 0 ? null : cache.GetValueOrDefault(text);
                if (answer is null && text.Trim().Length > 0)
                {
                    failed++;
                    if (s.AiOnFailure == AiOnFailure.RejectRow) { st.Rejected++; reject(new RowRejection(0, s.Name, "the model gave no valid answer")); continue; }
                }
                var o = new object?[r.Length + extra];
                Array.Copy(r, o, r.Length);
                Array.Copy(AiEnrichProtocol.Values(s, answer, _ai!.ModelName), 0, o, r.Length, extra);
                outRows.Add(o);
            }
            batch.Clear();
            return outRows;
        }

        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            batch.Add(r);
            if (batch.Count < AiEnrichProtocol.BatchSize * 4) continue;
            foreach (var o in await Flush()) { st.Out++; yield return o; }
        }
        if (batch.Count > 0) foreach (var o in await Flush()) { st.Out++; yield return o; }
        st.Note = $"{cache.Count:N0} distinct texts, {calls:N0} model call(s), {failed:N0} without a valid answer";
    }

    private static async IAsyncEnumerable<object?[]> Where(IAsyncEnumerable<object?[]> input, StepStats st, Func<object?[], bool> keep, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            if (!keep(r)) continue;
            st.Out++;
            yield return r;
        }
    }

    private static async IAsyncEnumerable<object?[]> Map(IAsyncEnumerable<object?[]> input, StepStats st, Func<object?[], object?[]> f, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            st.Out++;
            yield return f(r);
        }
    }

    private static async IAsyncEnumerable<object?[]> Expand(IAsyncEnumerable<object?[]> input, StepStats st, Func<object?[], IEnumerable<object?[]>> f, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            foreach (var o in f(r)) { st.Out++; yield return o; }
        }
    }

    /// <summary>Adds the time spent waiting for each row of the stream to st.InclusiveTicks.</summary>
    public static async IAsyncEnumerable<object?[]> Timed(IAsyncEnumerable<object?[]> input, StepStats st, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var e = input.GetAsyncEnumerator(ct);
        while (true)
        {
            var t0 = Stopwatch.GetTimestamp();
            var more = await e.MoveNextAsync();
            st.InclusiveTicks += Stopwatch.GetTimestamp() - t0;
            if (!more) yield break;
            yield return e.Current;
        }
    }

    private static void Guard(StepStats st, long n, string what)
    {
        if (n > st.Held) st.Held = n;
        if (n > SchemaFlow.MaxBlockingRows)
            throw new RunFailedException($"{what} holds more than {SchemaFlow.MaxBlockingRows:N0} rows in memory. Filter or aggregate earlier, or push the work to the database with a custom query.");
    }

    /// <summary>Composite key text: values normalised so 42, 42.0 and "42" match; NULL is distinct from empty.</summary>
    public static string Key(object?[] r, int[] idx, bool preserveText = false)
    {
        if (idx.Length == 1)
        {
            var value = r[idx[0]];
            var part = KeyPart(value,preserveText);
            return preserveText && value is not null and not DBNull && part.StartsWith('\0') ? "\0"+part : part;
        }
        var sb = new StringBuilder();
        foreach (var i in idx)
        {
            if (r[i] is null or DBNull) { sb.Append("-:"); continue; }
            var part = KeyPart(r[i],preserveText);
            sb.Append(part.Length).Append(':').Append(part);
        }
        return sb.ToString();
    }

    private static string KeyPart(object? v, bool preserveText = false) => Expression.Normalize(v) switch
    {
        null => "\u0000",
        string s => preserveText ? s : s.Trim(),
        long l => l.ToString(CultureInfo.InvariantCulture),
        decimal m => m == decimal.Truncate(m) ? decimal.Truncate(m).ToString(CultureInfo.InvariantCulture) : m.ToString("G29", CultureInfo.InvariantCulture),
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        var o => Values.Text(o!)
    };

    /// <summary>Fuzzy deduplicate: holds the rows, groups near-duplicates (FuzzyText.Cluster), then removes or marks them.</summary>
    private static async IAsyncEnumerable<object?[]> FuzzyDedup(IAsyncEnumerable<object?[]> input, StepStats st, int[] keys, double threshold, bool mark, bool keepLast,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = new List<object?[]>();
        await foreach (var r in input.WithCancellation(ct)) { st.In++; rows.Add(r); Guard(st, rows.Count, "Fuzzy match"); }
        var norm = rows.Select(r => keys.Select(k => FuzzyText.Normalize(Convert.ToString(r[k], System.Globalization.CultureInfo.InvariantCulture))).ToArray()).ToList();
        var (group, score) = FuzzyText.Cluster(norm, threshold);
        if (mark)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var o = new object?[rows[i].Length + 2];
                Array.Copy(rows[i], o, rows[i].Length);
                o[^2] = (long)group[i]; o[^1] = score[i];
                st.Out++;
                yield return o;
            }
            yield break;
        }
        var keep = new Dictionary<int, int>();
        for (var i = 0; i < rows.Count; i++) if (keepLast || !keep.ContainsKey(group[i])) keep[group[i]] = i;
        foreach (var i in keep.Values.Order()) { st.Out++; yield return rows[i]; }
    }

    private static async IAsyncEnumerable<object?[]> Dedup(IAsyncEnumerable<object?[]> input, StepStats st, int[] keys, bool keepLast, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!keepLast)
        {
            var seen = new HashSet<string>();
            await foreach (var r in input.WithCancellation(ct))
            {
                st.In++;
                if (!seen.Add(Key(r, keys))) continue;
                Guard(st, seen.Count, "Deduplicate");
                st.Out++;
                yield return r;
            }
            yield break;
        }
        var last = new Dictionary<string, (long Order, object?[] Row)>();
        long n = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            last[Key(r, keys)] = (n++, r);
            Guard(st, last.Count, "Deduplicate (keep last)");
        }
        foreach (var (_, row) in last.Values.OrderBy(v => v.Order)) { st.Out++; yield return row; }
    }

    private static Comparer<object?[]> RowComparer((int Index, bool Desc)[] keys) => Comparer<object?[]>.Create((a, b) =>
    {
        foreach (var (i, desc) in keys)
        {
            var x = Expression.Normalize(a[i]); var y = Expression.Normalize(b[i]);
            var c = x is null ? (y is null ? 0 : -1) : y is null ? 1 : Values.Compare(x, y);
            if (c != 0) return desc ? -c : c;
        }
        return 0;
    });

    private static object? Num(object? raw) => Expression.Normalize(raw) switch
    {
        null => null,
        double d => d,
        var v => Convert.ToDecimal(v, CultureInfo.InvariantCulture)
    };

    private static object? Add(object? a, object? b) => (a, b) switch
    {
        (null, _) => b,
        (_, null) => a,
        (double x, var y) => x + Convert.ToDouble(y, CultureInfo.InvariantCulture),
        (var x, double y) => Convert.ToDouble(x, CultureInfo.InvariantCulture) + y,
        _ => (decimal)a + (decimal)b
    };

    private static object? Divide(object? sum, long n) => sum switch
    {
        null => null,
        _ when n == 0 => null,
        double d => d / n,
        _ => (decimal)sum / n
    };

    /// <summary>
    /// Window calculations: rows are held in memory, grouped by the partition columns and ordered by the sort keys
    /// (stable, so ties keep input order). Output keeps the input row order and appends one column per calculation.
    /// </summary>
    private static async IAsyncEnumerable<object?[]> WindowRows(IAsyncEnumerable<object?[]> input, StepStats st, int[] parts, (int Index, bool Desc)[] keys,
        (WindowSpec W, int Col)[] calcs, IReadOnlyList<FlowColumn> outTypes, [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = new List<object?[]>();
        await foreach (var r in input.WithCancellation(ct)) { st.In++; rows.Add(r); Guard(st, rows.Count, "Window"); }
        var extra = new object?[rows.Count][];
        for (var i = 0; i < rows.Count; i++) extra[i] = new object?[calcs.Length];
        var cmp = RowComparer(keys);
        var groups = new Dictionary<string, List<int>>();
        for (var i = 0; i < rows.Count; i++)
        {
            var k = parts.Length == 0 ? "" : Key(rows[i], parts);
            if (!groups.TryGetValue(k, out var list)) groups[k] = list = [];
            list.Add(i);
        }
        foreach (var members in groups.Values)
        {
            ct.ThrowIfCancellationRequested();
            var ordered = members.OrderBy(i => rows[i], cmp).ToArray();
            for (var c = 0; c < calcs.Length; c++)
            {
                var (w, col) = calcs[c];
                var t = outTypes[c].Type;
                object? V(int rowIx) => col < 0 ? null : rows[rowIx][col];
                void Set(int rowIx, object? v) => extra[rowIx][c] = Clr(v, t);
                switch (w.Function)
                {
                    case WindowFunction.RowNumber:
                        for (var p = 0; p < ordered.Length; p++) Set(ordered[p], (long)(p + 1));
                        break;
                    case WindowFunction.Rank or WindowFunction.DenseRank:
                    {
                        long rank = 0, dense = 0;
                        for (var p = 0; p < ordered.Length; p++)
                        {
                            if (p == 0 || cmp.Compare(rows[ordered[p - 1]], rows[ordered[p]]) != 0) { rank = p + 1; dense++; }
                            Set(ordered[p], w.Function == WindowFunction.Rank ? rank : dense);
                        }
                        break;
                    }
                    case WindowFunction.RunningCount:
                        for (var p = 0; p < ordered.Length; p++) Set(ordered[p], (long)(p + 1));
                        break;
                    case WindowFunction.RunningSum:
                    {
                        object? sum = null;
                        foreach (var ix in ordered) { sum = Add(sum, Num(V(ix))); Set(ix, sum); }
                        break;
                    }
                    case WindowFunction.Previous or WindowFunction.Next:
                    {
                        var off = (w.Size ?? 1) * (w.Function == WindowFunction.Previous ? -1 : 1);
                        for (var p = 0; p < ordered.Length; p++)
                        {
                            var q = p + off;
                            Set(ordered[p], q >= 0 && q < ordered.Length ? V(ordered[q]) : null);
                        }
                        break;
                    }
                    case WindowFunction.MovingAverage:
                    {
                        var size = w.Size ?? 3;
                        for (var p = 0; p < ordered.Length; p++)
                        {
                            object? sum = null; long n = 0;
                            for (var q = Math.Max(0, p - size + 1); q <= p; q++)
                                if (Num(V(ordered[q])) is { } v) { sum = Add(sum, v); n++; }
                            Set(ordered[p], Divide(sum, n));
                        }
                        break;
                    }
                    default:
                    {
                        object? sum = null, min = null, max = null; long n = 0;
                        foreach (var ix in ordered)
                        {
                            var v = Expression.Normalize(V(ix));
                            if (v is null) continue;
                            n++;
                            if (w.Function is WindowFunction.GroupSum or WindowFunction.GroupAvg or WindowFunction.PercentOfGroup) sum = Add(sum, Num(v));
                            if (min is null || Values.Compare(v, min) < 0) min = v;
                            if (max is null || Values.Compare(v, max) > 0) max = v;
                        }
                        foreach (var ix in ordered)
                        {
                            object? r = w.Function switch
                            {
                                WindowFunction.GroupSum => sum,
                                WindowFunction.GroupCount => (long)ordered.Length,
                                WindowFunction.GroupAvg => Divide(sum, n),
                                WindowFunction.GroupMin => min,
                                WindowFunction.GroupMax => max,
                                WindowFunction.PercentOfGroup => Num(V(ix)) is { } v && sum is not null && Convert.ToDecimal(sum, CultureInfo.InvariantCulture) != 0
                                    ? Math.Round(Convert.ToDecimal(v, CultureInfo.InvariantCulture) * 100m / Convert.ToDecimal(sum, CultureInfo.InvariantCulture), 4)
                                    : null,
                                _ => null
                            };
                            Set(ix, r);
                        }
                        break;
                    }
                }
            }
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var o = new object?[rows[i].Length + calcs.Length];
            Array.Copy(rows[i], o, rows[i].Length);
            Array.Copy(extra[i], 0, o, rows[i].Length, calcs.Length);
            st.Out++;
            yield return o;
        }
        st.Note = $"{groups.Count:N0} group(s)";
    }

    private static async IAsyncEnumerable<object?[]> SortRows(IAsyncEnumerable<object?[]> input, StepStats st, (int Index, bool Desc)[] keys, [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = new List<object?[]>();
        await foreach (var r in input.WithCancellation(ct)) { st.In++; rows.Add(r); Guard(st, rows.Count, "Sort"); }
        var cmp = Comparer<object?[]>.Create((a, b) =>
        {
            foreach (var (i, desc) in keys)
            {
                var x = Expression.Normalize(a[i]); var y = Expression.Normalize(b[i]);
                var c = x is null ? (y is null ? 0 : -1) : y is null ? 1 : Values.Compare(x, y);
                if (c != 0) return desc ? -c : c;
            }
            return 0;
        });
        // OrderBy is stable, so rows with equal keys keep their input order.
        foreach (var r in rows.OrderBy(r => r, cmp)) { st.Out++; yield return r; }
    }

    private sealed class Agg(AggregateFunction f)
    {
        public long Count;
        public decimal SumM;
        public double SumD;
        public bool UseDouble;
        public object? MinMax;
        public HashSet<string>? Distinct = f == AggregateFunction.CountDistinct ? [] : null;

        public void Add(object? raw)
        {
            var v = Expression.Normalize(raw);
            if (f == AggregateFunction.Count) { if (raw is not null || _countStar) Count++; return; }
            if (v is null) return;
            Count++;
            switch (f)
            {
                case AggregateFunction.CountDistinct: Distinct!.Add(KeyPart(v)); break;
                case AggregateFunction.Sum or AggregateFunction.Avg:
                    if (v is double d) { UseDouble = true; SumD += d; } else SumM += Convert.ToDecimal(v, CultureInfo.InvariantCulture);
                    break;
                case AggregateFunction.Min: if (MinMax is null || Values.Compare(v, MinMax) < 0) MinMax = v; break;
                case AggregateFunction.Max: if (MinMax is null || Values.Compare(v, MinMax) > 0) MinMax = v; break;
            }
        }

        private bool _countStar;
        public Agg Star() { _countStar = true; return this; }

        public object? Result(ColumnType t)
        {
            object? r = f switch
            {
                AggregateFunction.Count => Count,
                AggregateFunction.CountDistinct => (long)Distinct!.Count,
                AggregateFunction.Sum => Count == 0 ? null : UseDouble ? SumD + (double)SumM : SumM,
                AggregateFunction.Avg => Count == 0 ? null : UseDouble ? (SumD + (double)SumM) / Count : SumM / Count,
                _ => MinMax
            };
            return Clr(r, t);
        }
    }

    private static async IAsyncEnumerable<object?[]> AggregateRows(IAsyncEnumerable<object?[]> input, StepStats st, int[] groups,
        (AggregateFunction F, int Index)[] aggs, IReadOnlyList<FlowColumn> outCols, bool preserveKeyText, [EnumeratorCancellation] CancellationToken ct)
    {
        var table = new Dictionary<string, (object?[] Group, Agg[] Aggs)>();
        var order = new List<string>();
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            var key = groups.Length == 0 ? "" : Key(r, groups,preserveKeyText);
            if (!table.TryGetValue(key, out var entry))
            {
                entry = (groups.Select(g => r[g]).ToArray(), aggs.Select(a => a.Index < 0 ? new Agg(a.F).Star() : new Agg(a.F)).ToArray());
                table[key] = entry;
                order.Add(key);
                Guard(st, table.Count, "Aggregate");
            }
            for (var k = 0; k < aggs.Length; k++) entry.Aggs[k].Add(aggs[k].Index < 0 ? 1 : r[aggs[k].Index]);
        }
        if (groups.Length == 0 && table.Count == 0) { table[""] = ([], aggs.Select(a => a.Index < 0 ? new Agg(a.F).Star() : new Agg(a.F)).ToArray()); order.Add(""); }
        foreach (var key in order)
        {
            var (g, a) = table[key];
            var o = new object?[g.Length + a.Length];
            Array.Copy(g, o, g.Length);
            for (var k = 0; k < a.Length; k++) o[g.Length + k] = a[k].Result(outCols[g.Length + k].Type);
            st.Out++;
            yield return o;
        }
    }

    private static async IAsyncEnumerable<object?[]> DimensionMembers(IAsyncEnumerable<object?[]> input, StepStats stats, int[] indices,
        int width, bool preserveKeyText, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var row in input.WithCancellation(ct))
        {
            stats.In++;
            if (indices.Any(i => row[i] is null or DBNull)) throw new RunFailedException("A dimension member has an incomplete natural key.");
            var key = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Key(row,indices,preserveKeyText)));
            stats.Out++;
            yield return [..row, Convert.ToHexString(key)];
        }
        var unknown = new object?[width+1];
        unknown[^1] = StepDefinition.UnknownMember;
        stats.Out++;
        yield return unknown;
    }

    private async IAsyncEnumerable<object?[]> LookupRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, int[] leftKeys,
        IReadOnlyList<FlowColumn> broughtCols, int leftAt, [EnumeratorCancellation] CancellationToken ct)
    {
        if (s.Nearest)
        {
            await foreach (var r in NearestRows(input, st, s, leftKeys, broughtCols, ct)) yield return r;
            yield break;
        }
        if (s.Fuzzy)
        {
            await foreach (var r in FuzzyLookupRows(input, st, s, leftKeys, broughtCols, ct)) yield return r;
            yield break;
        }
        if (s.IsAsOf())
        {
            await foreach (var r in AsOfLookupRows(input, st, s, leftKeys, broughtCols, leftAt, ct)) yield return r;
            yield break;
        }
        // Load the lookup side once: key columns + columns to bring.
        var other = s.Other!;
        var keyCols = s.Keys.Select(k => other.Columns.First(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase))).ToList();
        var bring = s.BringColumns.Select(b => other.Columns.First(c => string.Equals(c.Name, b.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        var needed = keyCols.Select(column => s.PreserveKeyText ? column with { PreserveText = true } : column).Concat(bring).ToList();
        var table = new Dictionary<string, object?[]>();
        long dupKeys = 0, lookupRows = 0;
        var keyIdx = Enumerable.Range(0, keyCols.Count).ToArray();
        await foreach (var r in _others.ReadAsync(other, needed, ct))
        {
            lookupRows++;
            var key = Key(r, keyIdx,s.PreserveKeyText);
            if (keyIdx.Any(i => r[i] is null)) continue;
            if (!table.TryAdd(key, r[keyCols.Count..]))
            {
                if(s.RequireUniqueLookup) throw new RunFailedException($"Lookup {other.ObjectPath} contains a repeated key; the warehouse grain cannot be preserved.");
                dupKeys++;
            }
            Guard(st, table.Count, $"Lookup table {other.ObjectPath}");
        }
        st.Note = $"lookup {other.ObjectPath}: {lookupRows:N0} rows, {table.Count:N0} keys" + (dupKeys > 0 ? $", {dupKeys:N0} duplicate keys ignored (first kept)" : "");
        long unmatched = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            var found = table.TryGetValue(Key(r, leftKeys,s.PreserveKeyText), out var hit);
            if (!found)
            {
                unmatched++;
                if (s.JoinType == JoinType.Inner) continue;
            }
            var o = new object?[r.Length + bring.Count];
            Array.Copy(r, o, r.Length);
            if (found) for (var k = 0; k < bring.Count; k++) o[r.Length + k] = Clr(hit![k], broughtCols[k].Type);
            st.Out++;
            yield return o;
        }
        st.Note += $"; {unmatched:N0} input rows had no match ({(s.JoinType == JoinType.Inner ? "dropped" : "kept with NULLs")})";
    }

    /// <summary>
    /// Point-in-time lookup: every version of each key is kept, sorted by the date it became known; each input row takes
    /// the latest version dated at or before its own date (binary search). A version dated later is never used, so
    /// training rows cannot see the future; rows older than every version of their key get no match.
    /// </summary>
    private async IAsyncEnumerable<object?[]> AsOfLookupRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, int[] leftKeys,
        IReadOnlyList<FlowColumn> broughtCols, int leftAt, [EnumeratorCancellation] CancellationToken ct)
    {
        var other = s.Other!;
        var keyCols = s.Keys.Select(k => other.Columns.First(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase))).ToList();
        var bring = s.BringColumns.Select(b => other.Columns.First(c => string.Equals(c.Name, b.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        var at = other.Columns.First(c => string.Equals(c.Name, s.AsOfRight, StringComparison.OrdinalIgnoreCase));
        var keyIdx = Enumerable.Range(0, keyCols.Count).ToArray();
        var versions = new Dictionary<string, List<(double At, object?[] Values)>>();
        long lookupRows = 0, undated = 0, held = 0;
        await foreach (var r in _others.ReadAsync(other, [.. keyCols, at, .. bring], ct))
        {
            lookupRows++;
            if (keyIdx.Any(i => r[i] is null)) continue;
            if (PointInTime(r[keyCols.Count]) is not { } t) { undated++; continue; }
            var key = Key(r, keyIdx,s.PreserveKeyText);
            if (!versions.TryGetValue(key, out var list)) versions[key] = list = [];
            list.Add((t, r[(keyCols.Count + 1)..]));
            Guard(st, ++held, $"Lookup table {other.ObjectPath}");
        }
        // Stable sort: two versions with the same date keep the order read, and the later one read wins.
        foreach (var list in versions.Values) if (list.Count > 1) { var sorted = list.OrderBy(v => v.At).ToList(); list.Clear(); list.AddRange(sorted); }
        st.Note = $"point-in-time lookup {other.ObjectPath}: {lookupRows:N0} rows, {versions.Count:N0} keys" + (undated > 0 ? $", {undated:N0} rows without a date ignored" : "");
        long unmatched = 0, tooEarly = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            object?[]? hit = null;
            if (versions.TryGetValue(Key(r, leftKeys,s.PreserveKeyText), out var list) && PointInTime(r[leftAt]) is { } t)
            {
                int lo = 0, hi = list.Count - 1, found = -1;
                while (lo <= hi) { var mid = (lo + hi) / 2; if (list[mid].At <= t) { found = mid; lo = mid + 1; } else hi = mid - 1; }
                if (found >= 0) hit = list[found].Values; else tooEarly++;
            }
            if (hit is null)
            {
                unmatched++;
                if (s.JoinType == JoinType.Inner) continue;
            }
            var o = new object?[r.Length + bring.Count];
            Array.Copy(r, o, r.Length);
            if (hit is not null) for (var k = 0; k < bring.Count; k++) o[r.Length + k] = Clr(hit[k], broughtCols[k].Type);
            st.Out++;
            yield return o;
        }
        st.Note += $"; {unmatched:N0} input rows had no match ({(s.JoinType == JoinType.Inner ? "dropped" : "kept with NULLs")})"
                   + (tooEarly > 0 ? $", of which {tooEarly:N0} {(tooEarly == 1 ? "was" : "were")} dated before the first known value of its key" : "");
    }

    /// <summary>A date or number as a sortable number (UTC ticks for dates); null when it is neither.</summary>
    internal static double? PointInTime(object? v) => v switch
    {
        null => null,
        DateTimeOffset d => d.UtcTicks,
        DateTime d => (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).Ticks,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue).Ticks,
        byte or short or int or long or float or double or decimal => Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture),
        string str when DateTimeOffset.TryParse(str, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) => d.UtcTicks,
        _ => null,
    };

    /// <summary>
    /// Lookup by location: each input row gets the closest point of the other object (haversine km), searched outward from
    /// its latitude in a latitude-sorted list and stopped once no closer point can exist.
    /// </summary>
    private async IAsyncEnumerable<object?[]> NearestRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, int[] leftKeys,
        IReadOnlyList<FlowColumn> broughtCols, [EnumeratorCancellation] CancellationToken ct)
    {
        var other = s.Other!;
        var keyCols = s.Keys.Select(k => other.Columns.First(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase))).ToList();
        var bring = s.BringColumns.Select(b => other.Columns.First(c => string.Equals(c.Name, b.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        var points = new List<(double Lat, double Lon, object?[] Row)>();
        long skipped = 0;
        await foreach (var r in _others.ReadAsync(other, keyCols.Concat(bring).ToList(), ct))
        {
            var la = ToDouble(r[0]); var lo = ToDouble(r[1]);
            if (!Geo.Valid(la, lo)) { skipped++; continue; }
            points.Add((la, lo, r[2..]));
            Guard(st, points.Count, $"Nearest lookup {other.ObjectPath}");
        }
        points.Sort((a, b) => a.Lat.CompareTo(b.Lat));
        var lats = points.Select(p => p.Lat).ToArray();
        st.Note = $"nearest {other.ObjectPath}: {points.Count:N0} locations" + (skipped > 0 ? $", {skipped:N0} without valid coordinates ignored" : "");
        const double KmPerDegreeLat = 111.19;
        long unmatched = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            var la = ToDouble(r[leftKeys[0]]); var lo = ToDouble(r[leftKeys[1]]);
            var best = -1; var bestKm = double.MaxValue;
            if (Geo.Valid(la, lo) && points.Count > 0)
            {
                var start = Array.BinarySearch(lats, la); if (start < 0) start = ~start;
                for (int lo2 = start - 1, hi = start; lo2 >= 0 || hi < points.Count;)
                {
                    var dLo = lo2 >= 0 ? (la - lats[lo2]) * KmPerDegreeLat : double.MaxValue;
                    var dHi = hi < points.Count ? (lats[hi] - la) * KmPerDegreeLat : double.MaxValue;
                    if (Math.Min(dLo, dHi) > bestKm) break;   // every remaining point is further north/south than the best
                    var i = dLo <= dHi ? lo2-- : hi++;
                    var km = Geo.DistanceKm(la, lo, points[i].Lat, points[i].Lon);
                    if (km < bestKm) { bestKm = km; best = i; }
                }
            }
            var found = best >= 0 && (s.MaxKm is not { } max || bestKm <= max);
            if (!found)
            {
                unmatched++;
                if (s.JoinType == JoinType.Inner) continue;
            }
            var o = new object?[r.Length + bring.Count + 1];
            Array.Copy(r, o, r.Length);
            if (found)
            {
                for (var k = 0; k < bring.Count; k++) o[r.Length + k] = Clr(points[best].Row[k], broughtCols[k].Type);
                o[^1] = Math.Round(bestKm, 4);
            }
            st.Out++;
            yield return o;
        }
        st.Note += $"; {unmatched:N0} input rows had no location{(s.MaxKm is { } m ? $" within {m} km" : "")} ({(s.JoinType == JoinType.Inner ? "dropped" : "kept with NULLs")})";
    }

    /// <summary>Lookup with similar (not equal) keys: names compared after FuzzyText normalisation; adds match_score.</summary>
    private async IAsyncEnumerable<object?[]> FuzzyLookupRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, int[] leftKeys,
        IReadOnlyList<FlowColumn> broughtCols, [EnumeratorCancellation] CancellationToken ct)
    {
        var other = s.Other!;
        var keyCols = s.Keys.Select(k => other.Columns.First(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase))).ToList();
        var bring = s.BringColumns.Select(b => other.Columns.First(c => string.Equals(c.Name, b.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        var index = new FuzzyText.Index();
        var payload = new List<object?[]>();
        long lookupRows = 0, dup = 0;
        string Norm(object? v) => FuzzyText.Normalize(Convert.ToString(v, CultureInfo.InvariantCulture));
        await foreach (var r in _others.ReadAsync(other, keyCols.Concat(bring).ToList(), ct))
        {
            lookupRows++;
            if (index.Add(Enumerable.Range(0, keyCols.Count).Select(i => Norm(r[i])).ToArray())) payload.Add(r[keyCols.Count..]);
            else dup++;
            Guard(st, payload.Count, $"Fuzzy lookup table {other.ObjectPath}");
        }
        st.Note = $"fuzzy lookup {other.ObjectPath}: {lookupRows:N0} rows, {index.Count:N0} distinct keys" + (dup > 0 ? $", {dup:N0} duplicate or blank keys ignored" : "");
        long unmatched = 0, exact = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            var (id, score) = index.Best(leftKeys.Select(i => Norm(r[i])).ToArray(), s.FuzzyThreshold);
            if (id < 0) { unmatched++; if (s.JoinType == JoinType.Inner) continue; }
            else if (score >= 1) exact++;
            var o = new object?[r.Length + bring.Count + 1];
            Array.Copy(r, o, r.Length);
            if (id >= 0)
            {
                for (var k = 0; k < bring.Count; k++) o[r.Length + k] = Clr(payload[id][k], broughtCols[k].Type);
                o[^1] = score;
            }
            st.Out++;
            yield return o;
        }
        st.Note += $"; {exact:N0} exact after cleaning, {st.In - exact - unmatched:N0} similar, {unmatched:N0} without a match ({(s.JoinType == JoinType.Inner ? "dropped" : "kept with NULLs")})";
    }

    private static double ToDouble(object? v) => v switch
    {
        null => double.NaN,
        double d => d, float f => f, decimal m => (double)m, long l => l, int i => i, short sh => sh,
        string t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : double.NaN,
        _ => double.NaN,
    };

    private async IAsyncEnumerable<object?[]> UnionRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, IReadOnlyList<FlowColumn> cols,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in input.WithCancellation(ct)) { st.In++; st.Out++; yield return r; }
        var other = s.Other!;
        var wanted = cols.Select(c => new ForeignColumn(other.Columns.First(o => string.Equals(o.Name, c.Name, StringComparison.OrdinalIgnoreCase)).Name, c.Type)).ToList();
        long appended = 0;
        await foreach (var r in _others.ReadAsync(other, wanted, ct))
        {
            appended++;
            st.Out++;
            yield return r;
        }
        st.Note = $"appended {appended:N0} rows from {other.ObjectPath}";
    }

    private static async IAsyncEnumerable<object?[]> PivotRows(IAsyncEnumerable<object?[]> input, StepStats st, StepDefinition s, int[] groups, int pivot, int value,
        IReadOnlyList<FlowColumn> outCols, [EnumeratorCancellation] CancellationToken ct)
    {
        var slots = s.PivotValues.Select((v, i) => (v.Trim(), i)).ToDictionary(x => x.Item1, x => x.i, StringComparer.Ordinal);
        var table = new Dictionary<string, (object?[] Group, Agg[] Aggs)>();
        var order = new List<string>();
        long ignored = 0;
        await foreach (var r in input.WithCancellation(ct))
        {
            st.In++;
            var key = Key(r, groups);
            if (!table.TryGetValue(key, out var entry))
            {
                entry = (groups.Select(g => r[g]).ToArray(), s.PivotValues.Select(_ => new Agg(s.PivotFunction)).ToArray());
                table[key] = entry;
                order.Add(key);
                Guard(st, table.Count, "Pivot");
            }
            var p = r[pivot] is null ? null : Values.Text(Expression.Normalize(r[pivot])!).Trim();
            if (p is not null && slots.TryGetValue(p, out var slot)) entry.Aggs[slot].Add(r[value]);
            else ignored++;
        }
        foreach (var key in order)
        {
            var (g, a) = table[key];
            var o = new object?[g.Length + a.Length];
            Array.Copy(g, o, g.Length);
            for (var k = 0; k < a.Length; k++) o[g.Length + k] = a[k].Result(outCols[g.Length + k].Type);
            st.Out++;
            yield return o;
        }
        if (ignored > 0) st.Note = $"{ignored:N0} rows had a pivot value not in the list and were ignored";
    }

    /// <summary>Back from expression runtime types (long, decimal, double, DateTime) to the column's CLR type.</summary>
    public static object? Clr(object? v, ColumnType t)
    {
        if (v is null) return null;
        try
        {
            return t.Type switch
            {
                CanonicalType.Int32 => Convert.ToInt32(v, CultureInfo.InvariantCulture),
                CanonicalType.Int64 => Convert.ToInt64(v, CultureInfo.InvariantCulture),
                CanonicalType.Decimal => Math.Round(Convert.ToDecimal(v, CultureInfo.InvariantCulture), Math.Clamp(t.Scale ?? 2, 0, 28), MidpointRounding.AwayFromZero),
                CanonicalType.Double => Convert.ToDouble(v, CultureInfo.InvariantCulture),
                CanonicalType.Boolean => v is bool b ? b : Convert.ToBoolean(v, CultureInfo.InvariantCulture),
                CanonicalType.String => v is string s ? s : Values.Text(v),
                CanonicalType.Date => v is DateTime d ? d.Date : v,
                _ => v
            };
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or FormatException) { return null; }
    }
}
