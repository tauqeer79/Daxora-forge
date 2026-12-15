using System.Text.RegularExpressions;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

public sealed record ProjectStartObject(Guid ConnectionId, string ObjectPath);

/// <summary>One thing the project could do next, with the page where it is done.</summary>
public sealed record ProjectStartStep(string Title, string Why, string Link);

/// <summary>What was learnt about the chosen data: the recommended warehouse shape, the profiles, facts in plain words and a plan.</summary>
public sealed record ProjectStartPlan(ShapeAnalysis Shape, IReadOnlyList<ObjectProfile> Profiles, IReadOnlyList<string> Overview, IReadOnlyList<ProjectStartStep> Steps, string Description);

public sealed record ProjectStartRequest(string Name, string Description, string? Color, IReadOnlyList<ProjectStartObject> Objects, bool MoveConnections,
    Guid? ModelId, ModelStyle Shape, Guid? TargetConnectionId, string Schema, AutoSchedule Schedule, string NightlyTime);

public sealed record ProjectStartResult(Project Project, IReadOnlyList<AutoLoadResult> Built, string? ScenarioName, IReadOnlyList<string> Notes);

/// <summary>
/// The guided start of a project: pick the data, have it profiled and modelled (the same engine as Quick load), read what
/// was found and a suggested plan, then create the project and, when a warehouse is chosen, build the first pipelines in it.
/// </summary>
public sealed class ProjectStartService(ProjectService projects, AutoLoadService auto, Modeling.ModelAppService models, IProfileStore profiles, AccessGuard guard, AuditWriter audit)
{
    public async Task<ProjectStartPlan> AnalyzeAsync(IReadOnlyList<ProjectStartObject> objects, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (objects.Count == 0) throw new ValidationException("Choose at least one table or file.");
        var shape = await auto.AnalyzeShapeAsync(objects.Select(o => (o.ConnectionId, o.ObjectPath)).ToList(), ct);
        var model = await models.GetAsync(shape.ModelId, ct);
        var profs = new List<ObjectProfile>();
        foreach (var e in model.Entities) if (await profiles.GetAsync(e.ProfileId, ct) is { } p) profs.Add(p);
        return Plan(shape, profs);
    }

    private static readonly Regex Modified = new("(modif|updat|chang|lastedit|last_edit|timestamp|etl_?date|load_?date)", RegexOptions.IgnoreCase);
    private static readonly Regex Outcome = new("(^is_|^has_|active|churn|status|flag|default|fraud|won|converted|approved|paid|returned|cancel|success|outcome|target|label)", RegexOptions.IgnoreCase);
    private static readonly Regex BoolLike = new(@"^(?:y|n|yes|no|true|false|0|1|t|f)$", RegexOptions.IgnoreCase);
    private static readonly Regex IdLike = new(@"(^id$|_id$|[a-z]id$|^code$|_code$|^key$|_key$|number$|^no$|_no$)", RegexOptions.IgnoreCase);

    /// <summary>Facts and a plan from the profiles; pure, so it is unit-tested.</summary>
    public static ProjectStartPlan Plan(ShapeAnalysis shape, IReadOnlyList<ObjectProfile> profs)
    {
        static string Short(string path) => path.Replace('\\', '/').Split('/').Last();
        var overview = new List<string>();
        var rows = profs.Sum(p => p.RowCountEstimate ?? p.RowsScanned);
        overview.Add($"{profs.Count} table(s), about {rows:N0} rows in total.");
        if (profs.MaxBy(p => p.RowCountEstimate ?? p.RowsScanned) is { } big && profs.Count > 1)
            overview.Add($"Largest: {Short(big.ObjectPath)} ({big.RowCountEstimate ?? big.RowsScanned:N0} rows).");
        overview.Add(shape.Relationships.Count == 0 ? "No relationships between the tables were found." : $"{shape.Relationships.Count} relationship(s) found: {string.Join("; ", shape.Relationships.Take(3))}{(shape.Relationships.Count > 3 ? "; …" : "")}.");
        overview.Add($"Recommended shape: {shape.Recommended.Title}. {shape.Recommended.Why}");
        foreach (var p in profs)
        {
            var key = p.Columns.FirstOrDefault(c => c.Unique && c.NullPct == 0 && !c.Is(ColumnFlags.Measure))?.Name;
            var gaps = p.Columns.Count(c => c.NullPct > 0.05);
            overview.Add($"{Short(p.ObjectPath)}: {p.Columns.Count} columns, key {(key is null ? "not found" : key)}{(gaps > 0 ? $", {gaps} column(s) with empty values" : "")}{(p.DuplicatePct > 0 ? $", {p.DuplicatePct:P1} duplicate rows" : "")}.");
        }

        var steps = new List<ProjectStartStep>
        {
            new("Load the data into the warehouse", $"Builds {shape.Recommended.Tables.Count} table(s) as a {shape.Recommended.Title.ToLowerInvariant()}, with keys, quality rules and a scenario that runs them in order. Done by this wizard when you choose a warehouse.", "/quick-load"),
        };
        var gapCols = profs.SelectMany(p => p.Columns.Where(c => c.NullPct is > 0.01 and < 0.60 && !c.Is(ColumnFlags.Constant)).Select(c => (Table: Short(p.ObjectPath), c)))
            .OrderByDescending(x => x.c.NullPct).Take(3).ToList();
        if (gapCols.Count > 0)
            steps.Add(new("Add quality rules for empty values", string.Join(" ", gapCols.Select(x => $"{x.Table}.{x.c.Name} is empty in {x.c.NullPct:P1} of rows.")) + " Decide whether to reject, fill or warn.", "/data-quality"));
        foreach (var p in profs.Where(p => p.DuplicatePct > 0).Take(2))
            steps.Add(new($"Review repeated rows in {Short(p.ObjectPath)}", $"{p.DuplicatePct:P1} of profiled rows repeat. Confirm the business grain before removing transactions.", "/pipelines"));
        foreach (var p in profs)
        {
            var wm = p.Columns.FirstOrDefault(c => Modified.IsMatch(c.Name) && c.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset);
            if (wm is not null) { steps.Add(new($"Load {Short(p.ObjectPath)} incrementally", $"{wm.Name} shows when a row changed, so each run can read only new or changed rows.", "/pipelines")); break; }
        }
        foreach (var p in profs)
        {
            // Two-valued columns, the ones that read as an outcome first (is_active, churned, yes/no) rather than a place or a type.
            var target = p.Columns.Where(c => c.Distinct == 2 && c.NullPct < 0.20 && !IdLike.IsMatch(c.Name) && (p.RowsScanned == 0 || c.NonNull > 50))
                .OrderByDescending(c => Outcome.IsMatch(c.Name) || c.TopValues.All(v => BoolLike.IsMatch(v.Value))).FirstOrDefault();
            if (target is not null && (p.RowCountEstimate ?? p.RowsScanned) >= 100) { steps.Add(new($"Predict {target.Name}", $"{Short(p.ObjectPath)}.{target.Name} has two values ({string.Join(" / ", target.TopValues.Take(2).Select(v => v.Value))}), so a model can learn what drives it. Experiments trains and compares models; the best one scores new rows inside a pipeline.", "/experiments")); break; }
        }
        foreach (var p in profs)
        {
            var date = p.Columns.FirstOrDefault(c => c.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset && !Modified.IsMatch(c.Name));
            var measure = p.Columns.FirstOrDefault(c => c.Type.Type is CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64 && !IdLike.IsMatch(c.Name) && !c.Unique && c.Distinct > 10);
            if (date is not null && measure is not null && (p.RowCountEstimate ?? p.RowsScanned) >= 50)
            { steps.Add(new($"Forecast {measure.Name} over {date.Name}", $"{Short(p.ObjectPath)} has a date and a measure, so Predictions can forecast the coming periods with a confidence band.", "/predictions")); break; }
        }
        steps.Add(new("Let people ask questions in plain English", "Ask your data answers from approved queries only; Quick load drafts the first questions for the tables it builds.", "/ask"));
        steps.Add(new("Invite the team", "Add members with Viewer, Editor or Owner rights on the project page.", "/projects"));

        var description = $"{string.Join(", ", profs.Select(p => Short(p.ObjectPath)).Take(5))}{(profs.Count > 5 ? $" and {profs.Count - 5} more" : "")} from {string.Join(", ", profs.Select(p => p.ConnectionName).Distinct().Take(3))}; {shape.Recommended.Title.ToLowerInvariant()}.";
        return new(shape, profs, overview, steps, description.Length > 500 ? description[..500] : description);
    }

    /// <summary>Creates the project, makes it the working project, and builds the chosen shape into it when a warehouse was chosen.</summary>
    public async Task<ProjectStartResult> CreateAsync(ProjectStartRequest r, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var project = await projects.SaveAsync(null, r.Name, r.Description, r.Color, ct);
        await projects.SetFocusAsync(project.Id, ct);   // what is built next lands in the project
        var notes = new List<string>();
        if (r.MoveConnections)
            foreach (var cid in r.Objects.Select(o => o.ConnectionId).Distinct())
            {
                try { await projects.MoveAsync(ProjectItemKind.Connection, cid, project.Id, ct); }
                catch (AppException ex) { notes.Add($"A connection stayed shared: {ex.Message}"); }
            }
        IReadOnlyList<AutoLoadResult> built = [];
        string? scenario = null;
        if (r.ModelId is { } mid && r.TargetConnectionId is { } tid)
        {
            var (res, sc, n) = await auto.CreateFromModelAsync(mid, r.Shape, tid, r.Schema, r.Schedule, r.NightlyTime, null, ct);
            built = res; scenario = sc?.Name; notes.AddRange(n);
        }
        await audit.WriteAsync(user.UserName, "project.start", project.Name, $"{r.Objects.Count} object(s); {(built.Count == 0 ? "no pipelines built" : $"{built.Count(b => b.Ok)} pipeline(s) built")}", ct: ct);
        return new(project, built, scenario, notes);
    }
}
