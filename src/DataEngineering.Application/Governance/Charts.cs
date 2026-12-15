using System.Collections.Concurrent;
using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

public enum ColumnKind { Text, Number, Date, Boolean }

public sealed record ChartColumn(string Name, ColumnKind Kind, int Distinct, IReadOnlyList<string> TopValues);

/// <summary>The computed chart: an ECharts option, the aggregated table behind it and a KPI value when relevant.</summary>
public sealed record ChartResult(object Option, IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, decimal? Kpi, string? KpiLabel,
    long SourceRows, bool Truncated, string? Note);

/// <summary>Pure aggregation and ECharts option building, so it is unit-tested without a server.</summary>
public static class ChartEngine
{
    public const int MaxCategories = 500;

    public static object? Parse(object? v, ColumnKind k)
    {
        if (v is null || v is string { Length: 0 }) return null;
        switch (k)
        {
            case ColumnKind.Number:
                if (v is decimal or double or float or int or long or short) return Convert.ToDecimal(v, CultureInfo.InvariantCulture);
                return decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
            case ColumnKind.Date:
                if (v is DateTime dt) return dt;
                if (v is DateTimeOffset dto) return dto.UtcDateTime;
                if (v is DateOnly don) return don.ToDateTime(TimeOnly.MinValue);
                return DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var p) ? p : null;
            default:
                return v is DateTime t ? t.ToString(t.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Column kinds from the values (a CSV's text "12.5" is a number).</summary>
    public static List<ChartColumn> Describe(IReadOnlyList<string> names, IReadOnlyList<object?[]> rows)
    {
        var list = new List<ChartColumn>();
        for (var i = 0; i < names.Count; i++)
        {
            var vals = rows.Select(r => r[i]).Where(v => v is not null && v is not string { Length: 0 }).Take(2000).ToList();
            ColumnKind kind;
            if (vals.Count > 0 && vals.All(v => v is bool || v is string s && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase)))) kind = ColumnKind.Boolean;
            else if (vals.Count > 0 && vals.All(v => Parse(v, ColumnKind.Number) is not null)) kind = ColumnKind.Number;
            else if (vals.Count > 0 && vals.All(v => v is DateTime or DateTimeOffset or DateOnly || v is string s && s.Length >= 8 && (s.Contains('-') || s.Contains('/')) && Parse(v, ColumnKind.Date) is not null)) kind = ColumnKind.Date;
            else kind = ColumnKind.Text;
            var top = vals.GroupBy(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").OrderByDescending(g => g.Count()).Take(30).Select(g => g.Key).ToList();
            list.Add(new(names[i], kind, vals.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)).Distinct().Count(), top));
        }
        return list;
    }

    private static (string Key, object Sort) Bucket(object? raw, ColumnKind kind, ChartGrain grain)
    {
        if (raw is null) return ("(empty)", "~~~");
        if (kind == ColumnKind.Date && raw is DateTime d)
        {
            return grain switch
            {
                ChartGrain.Year => (d.Year.ToString(CultureInfo.InvariantCulture), d.Year),
                ChartGrain.Quarter => ($"{d.Year} Q{(d.Month - 1) / 3 + 1}", d.Year * 10 + (d.Month - 1) / 3),
                ChartGrain.Month => (d.ToString("yyyy-MM", CultureInfo.InvariantCulture), d.Year * 100 + d.Month),
                ChartGrain.Week => (ISOWeek.GetYear(d) + "-W" + ISOWeek.GetWeekOfYear(d).ToString("00", CultureInfo.InvariantCulture), ISOWeek.GetYear(d) * 100 + ISOWeek.GetWeekOfYear(d)),
                _ => (d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), d.Ticks),
            };
        }
        if (kind == ColumnKind.Number && raw is decimal n) return (n.ToString("0.##########", CultureInfo.InvariantCulture), n);
        var s = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "";
        return (s, s);
    }

    private sealed class Acc(ChartAgg agg)
    {
        public long Count; public decimal Sum; public decimal? Min, Max; public HashSet<string>? Set = agg == ChartAgg.CountDistinct ? [] : null;
        public void Add(object? v, bool rowCount)
        {
            if (rowCount) { Count++; return; }
            if (v is null) return;
            if (Set is not null) { Set.Add(Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""); return; }
            Count++;
            if (v is decimal d) { Sum += d; Min = Min is null || d < Min ? d : Min; Max = Max is null || d > Max ? d : Max; }
        }
        public decimal? Value => agg switch
        {
            ChartAgg.Count => Count, ChartAgg.CountDistinct => Set!.Count, ChartAgg.Sum => Sum,
            ChartAgg.Avg => Count == 0 ? null : Math.Round(Sum / Count, 6), ChartAgg.Min => Min, _ => Max,
        };
    }

    public static void SuggestMap(ChartDefinition chart, IReadOnlyList<ChartColumn> cols)
    {
        var autoName = chart.Measures.Count == 0 ? "" : $"{ChartEngine.MeasureLabel(chart.Measures[0])}{(chart.X is null ? "" : $" by {chart.X}")}";
        if (chart.Name.Length == 0 || chart.Name == autoName) chart.Name = $"Map of {chart.ObjectPath}";
        string? Find(string[] hints) => cols.Where(c => c.Kind == ColumnKind.Number).Select(c => c.Name)
            .FirstOrDefault(n => hints.Any(h => n.Equals(h, StringComparison.OrdinalIgnoreCase))) ?? cols.Where(c => c.Kind == ColumnKind.Number).Select(c => c.Name)
            .FirstOrDefault(n => hints.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase)));
        if (Find(["longitude", "lon", "lng", "long"]) is { } lon) chart.X = lon;
        var lat = Find(["latitude", "lat"]);
        chart.Measures = [new ChartMeasure { Agg = ChartAgg.Sum, Column = lat ?? chart.Measures.FirstOrDefault()?.Column }];
        chart.Grain = ChartGrain.None;
    }


    public static void Suggest(ChartDefinition chart, IReadOnlyList<ChartColumn> cols)
    {
        // Smart start: a date by month if there is one, otherwise the most useful text column; sum of the first measure-like number.
        var date = cols.FirstOrDefault(x => x.Kind == ColumnKind.Date);
        var cat = cols.Where(x => x.Kind == ColumnKind.Text && x.Distinct is > 1 and <= 50).OrderBy(x => x.Distinct).FirstOrDefault();
        var num = cols.FirstOrDefault(x => x.Kind == ColumnKind.Number && !System.Text.RegularExpressions.Regex.IsMatch(x.Name, "(^id$|_id$|Id$|year|code)", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        if (cat is not null) { chart.Type = ChartType.Bar; chart.X = cat.Name; chart.SortByValue = true; }
        else if (date is not null) { chart.Type = ChartType.Line; chart.X = date.Name; chart.Grain = ChartGrain.Month; chart.Descending = false; }
        chart.Measures = [num is null ? new ChartMeasure { Agg = ChartAgg.Count } : new ChartMeasure { Agg = ChartAgg.Sum, Column = num.Name }];
        if (chart.Name.Length == 0) chart.Name = $"{ChartEngine.MeasureLabel(chart.Measures[0])}{(chart.X is null ? "" : $" by {chart.X}")}";
    }

    public static string MeasureLabel(ChartMeasure m) => !string.IsNullOrWhiteSpace(m.Label) ? m.Label!
        : m.Agg == ChartAgg.Count && string.IsNullOrEmpty(m.Column) ? "Rows" : $"{m.Agg switch { ChartAgg.CountDistinct => "Distinct", ChartAgg.Avg => "Average", var a => a.ToString() }} of {m.Column}";

    public static bool Keep(object?[] r, IReadOnlyDictionary<string, int> ix, IReadOnlyDictionary<string, ColumnKind> kinds, IEnumerable<ChartFilter> filters)
    {
        foreach (var f in filters)
        {
            if (!ix.TryGetValue(f.Column, out var i)) continue;
            var kind = kinds[f.Column];
            var v = Parse(r[i], kind);
            string Text(object? x) => x is DateTime d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : Convert.ToString(x, CultureInfo.InvariantCulture) ?? "";
            int Cmp(string value) => kind switch
            {
                ColumnKind.Number when v is decimal a && Parse(value, ColumnKind.Number) is decimal b => a.CompareTo(b),
                ColumnKind.Date when v is DateTime a && Parse(value, ColumnKind.Date) is DateTime b => a.CompareTo(b),
                _ => string.Compare(Text(v), value, StringComparison.OrdinalIgnoreCase),
            };
            var ok = f.Op switch
            {
                FilterOp.NotEmpty => v is not null,
                FilterOp.Contains => Text(v).Contains(f.Value, StringComparison.OrdinalIgnoreCase),
                FilterOp.In => v is not null && f.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(x => Cmp(x) == 0),
                FilterOp.NotEquals => v is null || Cmp(f.Value) != 0,
                FilterOp.AtLeast => v is not null && Cmp(f.Value) >= 0,
                FilterOp.AtMost => v is not null && Cmp(f.Value) <= 0,
                _ => v is not null && Cmp(f.Value) == 0,
            };
            if (!ok) return false;
        }
        return true;
    }

    public static ChartResult Compute(ChartDefinition c, IReadOnlyList<string> names, IReadOnlyList<object?[]> rows, IReadOnlyList<ChartColumn> cols,
        IEnumerable<ChartFilter>? extraFilters = null, bool truncated = false)
    {
        var ix = names.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.OrdinalIgnoreCase);
        var kinds = cols.ToDictionary(x => x.Name, x => x.Kind, StringComparer.OrdinalIgnoreCase);
        var filters = c.Filters.Concat(extraFilters ?? []).Where(f => !string.IsNullOrWhiteSpace(f.Column)).ToList();
        var kept = rows.Where(r => Keep(r, ix, kinds, filters)).ToList();
        var measures = c.Measures.Count == 0 ? [new ChartMeasure { Agg = ChartAgg.Count }] : c.Measures;
        foreach (var m in measures.Where(m => !string.IsNullOrEmpty(m.Column) && !ix.ContainsKey(m.Column!)))
            throw new ValidationException($"Column '{m.Column}' is not in {c.ObjectPath}.");
        var note = filters.Count > 0 ? $"{kept.Count:N0} of {rows.Count:N0} rows after filters." : null;
        if (truncated) note = $"Sample: the first {rows.Count:N0} rows only; totals do not cover the whole table." + (note is null ? "" : " " + note);
        object? Val(object?[] r, ChartMeasure m) => string.IsNullOrEmpty(m.Column) ? null
            : Parse(r[ix[m.Column!]], m.Agg == ChartAgg.CountDistinct ? kinds[m.Column!] : ColumnKind.Number);

        // KPI: one number.
        if (c.Type == ChartType.Kpi || string.IsNullOrWhiteSpace(c.X))
        {
            var acc = new Acc(measures[0].Agg);
            foreach (var r in kept) acc.Add(Val(r, measures[0]), measures[0].Agg == ChartAgg.Count && string.IsNullOrEmpty(measures[0].Column));
            var label = MeasureLabel(measures[0]);
            return new(new { }, [label], [[acc.Value]], acc.Value, label, rows.Count, truncated, note);
        }
        if (!ix.ContainsKey(c.X!)) throw new ValidationException($"Column '{c.X}' is not in {c.ObjectPath}.");
        var xKind = kinds[c.X!];
        var hasSeries = !string.IsNullOrWhiteSpace(c.Series) && ix.ContainsKey(c.Series!);

        if (c.Type == ChartType.Map)
        {
            // X = longitude, first measure's column = latitude, Series = optional colour group. Up to 5,000 points.
            var latCol = measures[0].Column;
            if (latCol is null || !ix.ContainsKey(latCol)) throw new ValidationException("Choose the latitude column for the map.");
            var pts = new List<object?[]>();
            var groupNames = new List<string>();
            long bad = 0;
            foreach (var r in kept)
            {
                var lon = Parse(r[ix[c.X!]], ColumnKind.Number); var lat = Parse(r[ix[latCol]], ColumnKind.Number);
                if (lon is null || lat is null) { bad++; continue; }
                double la = Convert.ToDouble(lat, CultureInfo.InvariantCulture), lo = Convert.ToDouble(lon, CultureInfo.InvariantCulture);
                if (!Geo.Valid(la, lo)) { bad++; continue; }
                var g = hasSeries ? Convert.ToString(r[ix[c.Series!]], CultureInfo.InvariantCulture) ?? "" : "";
                if (hasSeries && !groupNames.Contains(g) && groupNames.Count < 12) groupNames.Add(g);
                pts.Add([Math.Round(la, 6), Math.Round(lo, 6), hasSeries ? Math.Max(0, groupNames.IndexOf(g)) : 0, g]);
                if (pts.Count >= 5000) break;
            }
            var mapNote = bad > 0 ? $"{bad:N0} row(s) without valid coordinates are not shown." : null;
            if (pts.Count >= 5000) mapNote = ((mapNote ?? "") + " Showing the first 5,000 points.").Trim();
            var mapOpt = new { dfMap = true, points = pts, groups = groupNames, tiles = ChartMaps.Tiles };
            var allNotes = string.Join(" ", new[] { note, mapNote }.Where(x => !string.IsNullOrEmpty(x)));
            return new(mapOpt, ["Latitude", "Longitude", hasSeries ? c.Series! : "Group"], pts.Select(p => new object?[] { p[0], p[1], p[3] }).Take(500).ToList(), null, null, rows.Count, truncated,
                allNotes.Length > 0 ? allNotes : null);
        }

        if (c.Type == ChartType.Scatter)
        {
            var yCol = measures[0].Column;
            var pts = kept.Select(r => new[] { Parse(r[ix[c.X!]], ColumnKind.Number), yCol is null ? null : Parse(r[ix[yCol]], ColumnKind.Number) })
                .Where(p => p[0] is not null && p[1] is not null).Take(5000).ToList();
            var opt = new
            {
                tooltip = new { trigger = "item" }, grid = new { left = 56, right = 24, top = 24, bottom = 48, containLabel = true },
                xAxis = new { type = "value", name = string.IsNullOrWhiteSpace(c.XTitle) ? c.X : c.XTitle, nameLocation = "middle", nameGap = 28, scale = true },
                yAxis = new { type = "value", name = yCol, scale = true },
                series = new object[] { new { type = "scatter", symbolSize = 7, data = pts, itemStyle = new { opacity = 0.7 } } },
            };
            return new(opt, [c.X!, yCol ?? ""], pts.Select(p => new object?[] { p[0], p[1] }).Take(500).ToList(), null, null, rows.Count, truncated, note);
        }

        // Group by (x bucket, series) → one accumulator per measure.
        var groups = new Dictionary<(string X, string S), Acc[]>();
        var xSort = new Dictionary<string, object>();
        var sNames = new List<string>();
        foreach (var r in kept)
        {
            var (xk, xs) = Bucket(Parse(r[ix[c.X!]], xKind), xKind, c.Grain);
            var sk = hasSeries ? Bucket(Parse(r[ix[c.Series!]], kinds[c.Series!]), kinds[c.Series!], ChartGrain.Month).Key : "";
            if (!groups.TryGetValue((xk, sk), out var accs))
            {
                accs = measures.Select(m => new Acc(m.Agg)).ToArray();
                groups[(xk, sk)] = accs;
                xSort.TryAdd(xk, xs);
                if (hasSeries && !sNames.Contains(sk)) sNames.Add(sk);
            }
            for (var k = 0; k < measures.Count; k++) accs[k].Add(Val(r, measures[k]), measures[k].Agg == ChartAgg.Count && string.IsNullOrEmpty(measures[k].Column));
        }
        decimal Total(string x) => groups.Where(g => g.Key.X == x).Sum(g => g.Value[0].Value ?? 0);
        var cats = xSort.Keys.ToList();
        IOrderedEnumerable<string> ordered = c.SortByValue
            ? (c.Descending ? cats.OrderByDescending(Total) : cats.OrderBy(Total))
            : (c.Descending && xKind == ColumnKind.Text ? cats.OrderBy(x => x == "(empty)").ThenBy(x => x, StringComparer.OrdinalIgnoreCase) : cats.OrderBy(x => xSort[x] is string ? 1 : 0).ThenBy(x => xSort[x] as IComparable ?? x));
        cats = ordered.ToList();
        if (!c.SortByValue && xKind != ColumnKind.Text && c.Descending && c.Type is not (ChartType.Line or ChartType.Area)) cats.Reverse();
        var topNote = (string?)null;
        var limit = c.TopN is > 0 ? c.TopN!.Value : MaxCategories;
        if (cats.Count > limit)
        {
            if (c.TopN is null) topNote = $"Showing the first {MaxCategories} of {cats.Count:N0} categories; set Top N or a time grain.";
            cats = c.TopN is > 0 && !c.SortByValue ? cats.OrderByDescending(Total).Take(limit).OrderBy(cats.IndexOf).ToList() : cats.Take(limit).ToList();
        }
        if (sNames.Count > 20) { sNames = sNames.OrderByDescending(s => groups.Where(g => g.Key.S == s).Sum(g => g.Value[0].Value ?? 0)).Take(20).ToList(); topNote ??= "Showing the 20 largest series."; }
        note = string.Join(" ", new[] { note, topNote }.Where(x => x is not null));

        decimal? Cell(string x, string s, int m) => groups.TryGetValue((x, s), out var a) ? a[m].Value : null;
        var tableCols = new List<string> { c.X! };
        if (hasSeries) tableCols.Add(c.Series!);
        tableCols.AddRange(measures.Select(MeasureLabel));
        var tableRows = new List<object?[]>();
        foreach (var x in cats)
            foreach (var s in hasSeries ? sNames : [""])
                if (groups.ContainsKey((x, s)))
                    tableRows.Add([x, .. hasSeries ? new object?[] { s } : [], .. measures.Select((_, m) => (object?)Cell(x, s, m))]);

        object option = c.Type switch
        {
            ChartType.Pie or ChartType.Donut or ChartType.Funnel => new
            {
                tooltip = new { trigger = "item" },
                legend = new { type = "scroll", bottom = 0 },
                series = new object[]
                {
                    c.Type == ChartType.Funnel
                        ? new { type = "funnel", left = "10%", width = "80%", top = 16, bottom = 40, sort = "descending", label = new { show = true, position = "inside" }, data = cats.Select(x => new { name = x, value = cats.Count > 0 ? Cell(x, hasSeries ? sNames.FirstOrDefault() ?? "" : "", 0) : null }).ToList() }
                        : (object)new { type = "pie", radius = c.Type == ChartType.Donut ? new object[] { "45%", "72%" } : new object[] { "0%", "72%" }, center = new[] { "50%", "45%" },
                            itemStyle = new { borderColor = "#fff", borderWidth = 2, borderRadius = c.Type == ChartType.Donut ? 6 : 0 },
                            label = new { show = c.ShowLabels || cats.Count <= 8, formatter = "{b}: {d}%" },
                            data = cats.Select(x => new { name = x, value = hasSeries ? sNames.Sum(s => Cell(x, s, 0) ?? 0) : Cell(x, "", 0) }).ToList() },
                },
            },
            ChartType.Heatmap => Heatmap(c, cats, hasSeries ? sNames : [""], measures, Cell),
            _ => Cartesian(c, cats, hasSeries ? sNames : null, measures, Cell),
        };
        decimal? kpi = null;
        return new(option, tableCols, tableRows, kpi, null, rows.Count, truncated, note.Length == 0 ? null : note);
    }

    private static object Cartesian(ChartDefinition c, List<string> cats, List<string>? series, IReadOnlyList<ChartMeasure> measures, Func<string, string, int, decimal?> cell)
    {
        var horizontal = c.Type == ChartType.HorizontalBar;
        var kind = c.Type is ChartType.Line or ChartType.Area ? "line" : "bar";
        var stack = c.Type is ChartType.StackedBar or ChartType.Area ? "total" : null;
        var list = new List<object>();
        if (series is not null)
            foreach (var s in series)
                list.Add(Series(kind, s, cats.Select(x => cell(x, s, 0)).ToList(), stack, c));
        else
            for (var m = 0; m < measures.Count; m++)
                list.Add(Series(kind, MeasureLabel(measures[m]), cats.Select(x => cell(x, "", m)).ToList(), stack, c, m > 0 && kind == "bar" && measures.Count == 2 ? 1 : 0));
        var category = new { type = "category", data = cats, name = string.IsNullOrWhiteSpace(c.XTitle) ? null : c.XTitle, nameLocation = "middle", nameGap = 30, axisLabel = new { rotate = !horizontal && cats.Count > 12 ? 35 : 0, hideOverlap = true }, axisTick = new { alignWithLabel = true } };
        object value = measures.Count == 2 && series is null && kind == "bar"
            ? new object[] { new { type = "value", name = MeasureLabel(measures[0]) }, new { type = "value", name = MeasureLabel(measures[1]), splitLine = new { show = false } } }
            : new { type = "value", splitLine = new { lineStyle = new { color = "#eef1f5" } } };
        return new
        {
            tooltip = new { trigger = "axis", axisPointer = new { type = kind == "line" ? "line" : "shadow" } },
            legend = list.Count > 1 ? new { type = "scroll", top = 0 } : null,
            grid = new { left = 16, right = 24, top = list.Count > 1 ? 36 : 20, bottom = 16, containLabel = true },
            dataZoom = cats.Count > 40 && !horizontal ? new object[] { new { type = "inside" }, new { type = "slider", height = 16, bottom = 0 } } : null,
            xAxis = horizontal ? value : category,
            yAxis = horizontal ? (object)new { type = "category", data = cats, inverse = true } : value,
            series = list,
        };
    }

    private static object Series(string kind, string name, List<decimal?> data, string? stack, ChartDefinition c, int yAxisIndex = 0) => new
    {
        type = kind, name, data, stack, yAxisIndex = yAxisIndex == 0 ? (int?)null : yAxisIndex,
        smooth = kind == "line" ? 0.25 : (double?)null,
        areaStyle = c.Type == ChartType.Area ? new { opacity = 0.25 } : null,
        showSymbol = kind == "line" && data.Count <= 60 ? true : (bool?)null,
        barMaxWidth = kind == "bar" ? 46 : (int?)null,
        itemStyle = kind == "bar" ? new { borderRadius = c.Type == ChartType.HorizontalBar ? new[] { 0, 4, 4, 0 } : new[] { 4, 4, 0, 0 } } : null,
        label = c.ShowLabels ? new { show = true, position = c.Type == ChartType.HorizontalBar ? "right" : "top", fontSize = 10 } : null,
    };

    private static object Heatmap(ChartDefinition c, List<string> xs, List<string> ys, IReadOnlyList<ChartMeasure> measures, Func<string, string, int, decimal?> cell)
    {
        var data = new List<object?[]>();
        decimal max = 0;
        for (var i = 0; i < xs.Count; i++)
            for (var j = 0; j < ys.Count; j++)
                if (cell(xs[i], ys[j], 0) is { } v) { data.Add([i, j, v]); max = Math.Max(max, v); }
        return new
        {
            tooltip = new { position = "top" },
            grid = new { left = 16, right = 24, top = 16, bottom = 56, containLabel = true },
            xAxis = new { type = "category", data = xs, splitArea = new { show = true } },
            yAxis = new { type = "category", data = ys, splitArea = new { show = true } },
            visualMap = new { min = 0, max, calculable = true, orient = "horizontal", left = "center", bottom = 0, inRange = new { color = new[] { "#ecfdf3", "#5ed39a", "#0e9f4f", "#065f46" } } },
            series = new object[] { new { type = "heatmap", name = MeasureLabel(measures[0]), data, label = new { show = c.ShowLabels } } },
        };
    }
}

/// <summary>Saved charts and dashboards. Data is read through the connectors (capped), cached briefly, aggregated in the app.</summary>
public sealed class ChartService(IChartRepository charts, IDashboardRepository dashboards, Pipelines.PipelineAppService reader, IConnectionRepository connections,
    AccessGuard guard, AuditWriter audit, SensitiveDataService sensitive, Platform.ProjectService projectService)
{
    public const int MaxRows = 200_000;
    private static readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<string> Names, IReadOnlyList<object?[]> Rows, List<ChartColumn> Cols)> Cache = new();
    private static readonly ConcurrentDictionary<string, Task<(IReadOnlyList<string> Names, IReadOnlyList<object?[]> Rows, List<ChartColumn> Cols)>> InFlight = new();

    public async Task<(IReadOnlyList<string> Names, IReadOnlyList<object?[]> Rows, List<ChartColumn> Cols)> DataAsync(Guid connectionId, string objectPath, bool refresh = false, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        // A cached table still belongs to its connection's project. Recheck access on every read
        // so removing membership or disabling the connection takes effect immediately.
        var connection = await connections.GetAsync(connectionId, ct) ?? throw new NotFoundException("The chart connection is unavailable.");
        var scope = await projectService.ScopeAsync(ct);
        if (!scope.CanView(connection.ProjectId) || connection.IsDisabled)
            throw new NotFoundException("The chart connection is unavailable.");
        var key = $"{TenantContext.Current}|{connectionId:N}|{objectPath}";
        IReadOnlyList<string> names; IReadOnlyList<object?[]> rows; List<ChartColumn> cols;
        if (!refresh && Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(2)) (names, rows, cols) = (hit.Names, hit.Rows, hit.Cols);
        else
        {
            // Several charts on one page often read the same table: they share one read instead of each reading it.
            // The read and the column summary run off the page's thread, so a large file never freezes the screen.
            var task = InFlight.GetOrAdd(key, _ => Task.Run(async () =>
            {
                // One row over the limit tells "exactly the limit" apart from "more than the limit".
                var data = await reader.ReadApprovedAsync(connectionId, objectPath, null, MaxRows + 1, CancellationToken.None, forInsight: true);
                IReadOnlyList<string> n = data.Columns.Select(c => c.Name).ToList();
                return (n, data.Rows, ChartEngine.Describe(n, data.Rows));
            }));
            try { (names, rows, cols) = await task.WaitAsync(ct); }
            finally { if (task.IsCompleted) InFlight.TryRemove(key, out _); }
            Cache[key] = (DateTime.UtcNow, names, rows, cols);
            // Expired tables leave memory; at most 24 tables (each up to 200,000 rows) stay resident.
            foreach (var old in Cache.Where(x => DateTime.UtcNow - x.Value.At > TimeSpan.FromMinutes(2)).Select(x => x.Key).ToList()) Cache.TryRemove(old, out _);
            if (Cache.Count > 24) foreach (var old in Cache.OrderBy(x => x.Value.At).Take(8).Select(x => x.Key).ToList()) Cache.TryRemove(old, out _);
        }
        // The cache holds real values; masking is applied per caller so each user gets what they may see.
        var (masked, hidden) = await sensitive.ApplyAsync(connectionId, objectPath, names, rows, ct);
        if (hidden.Count == 0) return (names, rows, cols);
        return (names, masked, ChartEngine.Describe(names, masked));
    }

    public async Task<ChartResult> RunAsync(ChartDefinition c, IEnumerable<ChartFilter>? extra = null, bool refresh = false, CancellationToken ct = default)
    {
        if (c.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(c.ObjectPath)) throw new ValidationException("Choose the table the chart reads.");
        var (names, rows, cols) = await DataAsync(c.ConnectionId, c.ObjectPath, refresh, ct);
        var usable = extra?.Where(f => names.Contains(f.Column, StringComparer.OrdinalIgnoreCase)).ToList();
        var tooBig = rows.Count > MaxRows;
        if (tooBig && !c.AllowPartialData) throw new ValidationException(TooBigMessage(c.ObjectPath));
        // Off the request thread: grouping a large table takes a moment and must not freeze the page.
        return await Task.Run(() => ChartEngine.Compute(c, names, tooBig ? rows.Take(MaxRows).ToList() : rows, cols, usable, tooBig), ct);
    }

    public static string TooBigMessage(string objectPath) =>
        $"'{objectPath}' has more than {MaxRows:N0} rows. Charts read at most {MaxRows:N0} rows, so totals over this table would be wrong. " +
        "Chart a rolling aggregate of it instead (Rolling aggregates: daily, weekly or monthly totals in the warehouse), " +
        $"or, if a sample is acceptable, tick \"Use only the first {MaxRows:N0} rows\" in the chart editor.";

    public async Task<IReadOnlyList<ChartDefinition>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        return (await charts.ListAsync(ct)).Where(c => scope.SeesInsight(c.ProjectId)).ToList();
    }

    /// <summary>All charts the user may open (dashboards in a project can show charts from shared space).</summary>
    public async Task<IReadOnlyList<ChartDefinition>> OpenableAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        return (await charts.ListAsync(ct)).Where(c => scope.CanView(c.ProjectId)).ToList();
    }

    public async Task<ChartDefinition?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var c = await charts.GetAsync(id, ct);
        return c is not null && (await projectService.ScopeAsync(ct)).CanView(c.ProjectId) ? c : null;
    }

    public async Task<ChartDefinition> SaveAsync(ChartDefinition c, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        c.Name = Text.Clean(c.Name);
        if (c.Name.Length is 0 or > 120) throw new ValidationException("Give the chart a name (up to 120 characters).");
        if (await connections.GetAsync(c.ConnectionId, ct) is null) throw new ValidationException("Choose the table the chart reads.");
        if (c.Type != ChartType.Kpi && string.IsNullOrWhiteSpace(c.X)) throw new ValidationException("Choose the category (X) column, or use the KPI type.");
        if (c.Measures.Count is 0 or > 4) throw new ValidationException("Use 1 to 4 measures.");
        if (c.Measures.Any(m => m.Agg != ChartAgg.Count && string.IsNullOrWhiteSpace(m.Column))) throw new ValidationException("Every measure except Count needs a column.");
        var existing = await charts.GetAsync(c.Id, ct);
        if (existing is null && c.ProjectId is null) c.ProjectId = (await projectService.ScopeAsync(ct)).Focus;
        await projectService.RequireSaveAsync(existing?.ProjectId ?? c.ProjectId, c.ProjectId, ct);
        c.CreatedBy = existing?.CreatedBy ?? user.UserName;
        c.CreatedAt = existing?.CreatedAt ?? DateTimeOffset.UtcNow;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await charts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "chart.create" : "chart.update", c.Name, $"{c.Type} on {c.ObjectPath}", ct: ct);
        return c;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var c = await charts.GetAsync(id, ct) ?? throw new NotFoundException("The chart no longer exists.");
        await projectService.RequireEditAsync(c.ProjectId, ct);
        foreach (var d in (await dashboards.ListAsync(ct)).Where(d => d.Tiles.Any(t => t.ChartId == id)))
        { d.Tiles.RemoveAll(t => t.ChartId == id); await dashboards.SaveAsync(d, ct); }
        await charts.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "chart.delete", c.Name, ct: ct);
    }

    public async Task<IReadOnlyList<Dashboard>> DashboardsAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        return (await dashboards.ListAsync(ct)).Where(d => scope.SeesInsight(d.ProjectId)).ToList();
    }

    public async Task<Dashboard?> DashboardAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var d = await dashboards.GetAsync(id, ct);
        return d is not null && (await projectService.ScopeAsync(ct)).CanView(d.ProjectId) ? d : null;
    }

    /// <summary>Whether the current user may change a dashboard or chart in this project.</summary>
    public async Task<bool> CanEditAsync(Guid? projectId, CancellationToken ct = default)
    {
        var u = await guard.CurrentAsync(ct);
        return u is not null && RolePermissions.Has(u.Role, Permission.ManagePipelines) && (await projectService.ScopeAsync(ct)).CanEdit(projectId);
    }

    public async Task<Dashboard> SaveDashboardAsync(Dashboard d, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        d.Name = Text.Clean(d.Name);
        if (d.Name.Length is 0 or > 120) throw new ValidationException("Give the dashboard a name (up to 120 characters).");
        if (d.Tiles.Count > 40) throw new ValidationException("A dashboard can hold at most 40 tiles.");
        foreach (var t in d.Tiles) { t.Width = Math.Clamp(t.Width, 3, 12); t.Height = Math.Clamp(t.Height, 160, 720); }
        d.RefreshMinutes = Math.Clamp(d.RefreshMinutes, 0, 1440);
        var existing = await dashboards.GetAsync(d.Id, ct);
        if (existing is null && d.ProjectId is null) d.ProjectId = (await projectService.ScopeAsync(ct)).Focus;
        await projectService.RequireSaveAsync(existing?.ProjectId ?? d.ProjectId, d.ProjectId, ct);
        d.Subscriptions = existing?.Subscriptions ?? [];   // changed only through DashboardMailService
        d.CreatedBy = existing?.CreatedBy ?? user.UserName;
        d.CreatedAt = existing?.CreatedAt ?? DateTimeOffset.UtcNow;
        d.UpdatedAt = DateTimeOffset.UtcNow;
        await dashboards.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "dashboard.create" : "dashboard.update", d.Name, $"{d.Tiles.Count} tile(s)", ct: ct);
        return d;
    }

    public async Task DeleteDashboardAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var d = await dashboards.GetAsync(id, ct) ?? throw new NotFoundException("The dashboard no longer exists.");
        await projectService.RequireEditAsync(d.ProjectId, ct);
        await dashboards.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "dashboard.delete", d.Name, ct: ct);
    }
}


/// <summary>Street map tiles for map charts, loaded by the viewer's browser. Without internet access the points still show, on a blank background.</summary>
public static class ChartMaps
{
    public static string Tiles { get; set; } = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
}
