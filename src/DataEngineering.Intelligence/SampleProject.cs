using System.Text;
using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Platform;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public sealed record SampleProjectResult(Project Project, bool AlreadyExisted, IReadOnlyList<string> Parts, IReadOnlyList<string> Notes);

/// <summary>
/// A small, complete example project made from three CSV files (products, stores, sales): load, clean, a warehouse model
/// (two dimensions, a fact and a monthly summary), a prediction experiment and a chart. Everything is built with the same
/// services the screens use, so it can be opened, run, changed or deleted like any other project.
/// </summary>
public sealed class SampleProjectService(ProjectService projects, ConnectionAppService connections, GuidedService guided, DataIqService iq,
    ChartService charts, AuditWriter audit, AccessGuard guard)
{
    public const string ProjectName = "Sample overview";
    public const string WarehouseName = "Sample warehouse";
    static string Name(string file) => "Sample " + file;

    /// <summary>The three files. Each has a few deliberate flaws so the cleaning steps have something real to do.</summary>
    public static IReadOnlyDictionary<string, string> Files()
    {
        var price = new[] { 10, 20, 30, 40, 50, 60, 70, 80 };
        var products = new StringBuilder("product_id,product_name,price\n");
        for (var i = 1; i <= 8; i++) products.Append($"{i},{(i % 3 == 0 ? "  " : "")}product {i} {(i % 3 == 0 ? " " : "")},{price[i - 1]}\n");
        products.Append("3,  product 3  ,30\n");                       // a repeated row
        var stores = new StringBuilder("store_id,store_name,area\n");
        for (var i = 1; i <= 6; i++) stores.Append($"{i},Store {i},{(i % 2 == 0 ? "north" : " SOUTH")}\n");   // mixed case and a stray space
        var sales = new StringBuilder("sale_id,product_id,store_id,sale_date,revenue,status\n");
        for (var i = 1; i <= 240; i++)
        {
            var p = 1 + i % 8; var s = 1 + i % 6; var qty = 1 + i % 3;
            sales.Append($"{i},{p},{s},2026-{1 + i % 3:00}-{1 + i % 27:00},{price[p - 1] * qty},{(i % 12 == 0 ? "Cancelled" : "Completed")}\n");
        }
        return new Dictionary<string, string> { ["products.csv"] = products.ToString(), ["stores.csv"] = stores.ToString(), ["sales.csv"] = sales.ToString() };
    }

    public async Task<SampleProjectResult> CreateAsync(bool runNow = false, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var existing = (await projects.VisibleAsync(ct)).FirstOrDefault(p => string.Equals(p.Name, ProjectName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return new(existing, true, [], ["The sample project already exists; it was opened, not created again."]);

        // Connection names are unique across the platform: check them first so nothing is half-built.
        var taken = (await connections.ListAsync(true, ct)).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = Files().Keys.Select(Name).Append(WarehouseName).ToList();
        if (wanted.FirstOrDefault(taken.Contains) is { } clash)
            throw new ValidationException($"A connection named '{clash}' already exists, so the sample project cannot be created. Rename or delete that connection first.");

        var parts = new List<string>(); var notes = new List<string>();
        var project = await projects.SaveAsync(null, ProjectName,
            "Three small files taken through load, clean, a warehouse model and a prediction. Open Flow to see it, then Run all.", "#0e9f4f", ct);
        await projects.SetFocusAsync(project.Id, ct);

        var made = new Dictionary<string, ConnectionView>();
        foreach (var (name, csv) in Files())
        {
            var stored = await connections.UploadAsync("csv", new MemoryStream(Encoding.UTF8.GetBytes(csv)), name, ct);
            var c = new ConnectionInput { Name = Name(name), ConnectorKey = "csv", Role = ConnectionRole.Source };
            c.Settings["file"] = stored.Token; c.Settings["originalName"] = name;
            made[name] = await connections.SaveAsync(c, ct);
        }
        parts.Add("Load: three CSV sources (products, stores, sales)");
        var dst = new ConnectionInput { Name = WarehouseName, ConnectorKey = "csvexport", Role = ConnectionRole.Destination };
        dst.Settings["folder"] = "sample-warehouse";
        var wh = await connections.SaveAsync(dst, ct);

        var d = await guided.StartAsync(project.Id, "Build a sales warehouse from sales, products and stores with monthly revenue by product and area in the Sample warehouse", ct);
        d = await guided.RenameAsync(d.Id, d.Version, "Sample", ct);   // pipelines are named after the task: keep them apart from other warehouses
        d = await guided.UnderstandAsync(d.Id, d.Version, ct);
        // The planner asks about what it found in the data; the answers a person would give for this example.
        for (var round = 0; round < 4; round++)
        {
            var open = d.Clarifications.FirstOrDefault(q => q.Answer is null or "");
            if (open is null) break;
            var answer = open.Kind == "exclude" ? "Exclude them"
                : open.Options.FirstOrDefault(o => o.Contains(".product_id") || o.Contains(".store_id")) ?? open.Options[0];
            d = await guided.AnswerAsync(d.Id, d.Version, open.Id, answer, false, ct);
        }
        d = await guided.ProposeAsync(d.Id, d.Version, wh.Id, ct: ct);
        d = await guided.SetWarehouseDestinationAsync(d.Id, d.Version, wh.Id, "dbo", null, ct);

        // Cleaning: trim and tidy the text, drop the repeated product row, keep only completed sales.
        foreach (var item in d.Plan.Where(i => i.Design is not null).ToList())
        {
            var design = item.Design!;
            var cleaned = new List<StepDefinition>();
            if (item.Role == GuidedRole.Dimension)
            {
                var text = design.Columns.Where(c => c.TargetType.Type == CanonicalType.String).Select(c => c.SourceName).ToList();
                if (text.Count > 0) cleaned.Add(new() { Kind = StepKind.Clean, Name = "Trim spaces and tidy case", Columns = text, Trim = true, Case = TextCase.Title });
                var key = design.Columns.FirstOrDefault(c => c.SourceName.EndsWith("_id", StringComparison.OrdinalIgnoreCase));
                if (key is not null) cleaned.Add(new() { Kind = StepKind.Deduplicate, Name = "Remove repeated rows", Columns = [key.SourceName] });
            }
            if (cleaned.Count == 0) continue;
            design.Steps.InsertRange(0, cleaned);
            d = await guided.UpdateDesignAsync(d.Id, d.Version, design, ct, item.Id);
        }
        parts.Add("Clean: trim and tidy text, remove repeated rows, leave out cancelled sales");
        d = await guided.ApprovePlanAsync(d.Id, d.Version, ct);
        d = await guided.ConfirmDestinationAsync(d.Id, d.Version, ct);
        d = await guided.SetScheduleAsync(d.Id, d.Version, GuidedRefresh.Nightly, "02:00", null, true, ct);
        d = await guided.BuildAsync(d.Id, d.Version, ct);
        parts.Add("Warehouse model: dimensions, a sales fact and a monthly summary, run as one scenario");
        if (runNow)
        {
            try { await guided.RunAllAsync(d.Id, ct); notes.Add("Run all was started; watch the Flow turn green."); }
            catch (Exception ex) when (ex is AppException or InvalidOperationException) { notes.Add("Run all could not be started: " + ex.Message); }
        }

        try
        {
            var sales = made["sales.csv"];
            var exp = await iq.CreateExperimentAsync("Predict sale revenue", sales.Id, "sales.csv", "revenue",
                "Which product and store give high revenue? A first prediction on the sales file.", ct);
            var (run, _) = await iq.RunExperimentAsync(exp.Id, new("revenue", ["product_id", "store_id"]), ct);
            var model = await iq.RegisterAsync(exp.Id, run.Id, "Sale revenue", ct);
            parts.Add($"Prediction: experiment 'Predict sale revenue' and registered model v{model.Version}");
            var chart = await charts.SaveAsync(new ChartDefinition { Name = "Revenue by product", ConnectionId = sales.Id, ObjectPath = "sales.csv", X = "product_id",
                Measures = [new() { Agg = ChartAgg.Sum, Column = "revenue" }] }, ct);
            await charts.SaveDashboardAsync(new Dashboard { Name = "Sample overview", Tiles = [new() { ChartId = chart.Id, Width = 20, Height = 50 }] }, ct);
            parts.Add("Insight: a chart and a dashboard");
        }
        catch (Exception ex) when (ex is AppException or InvalidOperationException) { notes.Add("The prediction or chart part was skipped: " + ex.Message); }
        await audit.WriteAsync(user.UserName, "project.sample", project.Name, string.Join("; ", parts), ct: ct);
        return new(project, false, parts, notes);
    }
}
