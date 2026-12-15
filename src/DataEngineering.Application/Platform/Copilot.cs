using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

/// <summary>Where the person is: the route, and when it is the pipeline designer, the pipeline and the columns flowing through it.</summary>
public sealed record CopilotPage(string Route, Guid? PipelineId = null, string? PipelineName = null, IReadOnlyList<string>? Columns = null, bool CanEditPipeline = false,
    Guid? DatasetConnection = null, string? DatasetPath = null, string? ItemName = null)
{
    public bool InDesigner => Route.StartsWith("/pipelines/", StringComparison.OrdinalIgnoreCase) && Route.Length > "/pipelines/".Length;
    /// <summary>A page that works on one table (Experiments, Predictions, Profiling…) has told the copilot which one is chosen.</summary>
    public bool HasDataset => DatasetPath is { Length: > 0 };
}

public enum CopilotActionKind
{
    /// <summary>Open a page (Url).</summary>
    Navigate,
    /// <summary>Open the designer with a source and goal; the designer drafts the pipeline (Url).</summary>
    DraftPipeline,
    /// <summary>Draft a step in the open designer from Text (the designer applies it as a draft to review).</summary>
    DraftStep,
    /// <summary>Run the pipeline Id when the person confirms.</summary>
    RunPipeline,
    /// <summary>Run the scenario Id (the project's pipelines in order) when the person confirms.</summary>
    RunScenario,
    /// <summary>An action the open page carries out itself with Text (for example Experiments creating an experiment for a target column).</summary>
    PageAction,
}

public sealed record CopilotAction(CopilotActionKind Kind, string Label, string? Url = null, string? Text = null, Guid? Id = null);

/// <summary>What the copilot says back, and the actions it offers (each is a button; nothing changes until it is clicked).</summary>
public sealed record CopilotReply(string Text, IReadOnlyList<CopilotAction> Actions, bool FromAi = false);

public sealed record CopilotSuggestion(string Label, string Command);

/// <summary>
/// The copilot: one place to type what you want, on every page. A command is first matched by plain rules (open a page,
/// run or open a pipeline, start a pipeline from a table, add a step in the designer); when none fits and an LLM is
/// configured, the LLM chooses among those same actions. Every action is checked here (pages from a fixed list,
/// pipelines and tables that exist, permissions), and drafts still go through the designer's review before anything is saved.
/// </summary>
public sealed class CopilotService(PipelineAppService pipelines, Governance.CatalogAppService catalog, Operations.ScenarioAppService scenarios, ProjectService projects,
    ISettingsStore settings, ISecretProtector secrets, ILlmChat chat, AccessGuard guard, AuditWriter audit)
{
    public const int MaxCommand = 500;

    /// <summary>Pages the copilot can open: display name, route, and other words people use for it.</summary>
    public static readonly IReadOnlyList<(string Name, string Route, string[] Aka)> Pages =
    [
        ("Overview", "/overview", ["home", "workspace", "start"]),
        ("Data sources", "/data-sources", ["connections", "sources", "data source"]),
        ("Quick load", "/quick-load", ["quickload", "quick-load", "auto load"]),
        ("Pipelines", "/pipelines", ["pipeline list"]),
        ("New pipeline", "/pipelines/new", ["pipeline designer", "designer"]),
        ("Scenarios", "/scenarios", ["scenario"]),
        ("Runs", "/runs", ["run history", "history", "failed runs"]),
        ("Flow", "/flow", ["flow chart", "flow diagram"]),
        ("Dashboards", "/dashboards", ["dashboard"]),
        ("Charts", "/charts", ["chart"]),
        ("Ask your data", "/ask", ["ask", "questions", "ask data"]),
        ("Projects", "/projects", ["project list", "workspaces"]),
        ("New project", "/projects/new", ["project wizard", "start a project"]),
        ("Schedules", "/schedules", ["schedule", "timetable", "timetables"]),
        ("Freshness", "/freshness", ["freshness board", "stale"]),
        ("Monitoring", "/monitoring", ["monitor", "health"]),
        ("Needs attention", "/attention", ["attention", "problems", "alerts"]),
        ("Operations", "/monitor", ["monitor", "operations", "what is running", "monitoring hub"]),
        ("Catalog", "/catalog", ["data catalog", "tables"]),
        ("Lineage", "/lineage", ["data lineage"]),
        ("Data quality", "/data-quality", ["quality", "quality rules"]),
        ("Profiling", "/profiling", ["profiles", "profile"]),
        ("Data IQ", "/data-iq", ["dataiq", "explore", "exploration"]),
        ("Predictions", "/predictions", ["forecast", "forecasting", "models registry", "model registry", "predict"]),
        ("Experiments", "/experiments", ["experiment", "automl", "train a model", "machine learning", "ml"]),
        ("Models", "/models", ["warehouse model", "data model", "modeling"]),
        ("Notebooks", "/notebooks", ["notebook", "python notebook"]),
        ("Deployments", "/deployments", ["deploy", "deployment"]),
        ("Inbox", "/inbox", ["messages"]),
        ("Knowledge banks", "/knowledge", ["knowledge", "knowledge bank"]),
        ("Prompt Studio", "/prompts", ["prompts", "prompt studio"]),
        ("Runtime settings", "/admin/runtime", ["agents", "runtime", "runtime agents"]),
        ("Users & roles", "/admin/users", ["users", "roles", "members"]),
        ("LLM settings", "/admin/llm", ["llm", "ai settings", "model connection"]),
        ("Email settings", "/admin/email", ["email", "smtp", "mail"]),
        ("Organisation", "/admin/organization", ["organisation", "organization", "company"]),
    ];

    private static readonly Regex NavigateRx = new(@"^(?:go to|open|show(?: me)?|take me to|navigate to|switch to|view)\s+(?:the\s+)?(.+?)(?:\s+page)?$", RegexOptions.IgnoreCase);
    private static readonly Regex NewProjectRx = new(@"^(?:create|start|new|make|set up|setup)\b.*\bproject\b(?:\s+(?:called|named|for)\s+(.+))?$", RegexOptions.IgnoreCase);
    private static readonly Regex RunRx = new(@"^(?:run|start|execute|launch)\s+(?:the\s+)?(?:pipeline\s+)?(.+?)(?:\s+now)?$", RegexOptions.IgnoreCase);
    private static readonly Regex NewPipelineRx = new(@"^(?:create|build|make|new|draft|design)\b.*?\bpipeline\b(?:\s+(?:from|for|on|of)\s+(?:the\s+)?(.+?))?(?:\s+(?:that|which|to)\s+(.+))?$", RegexOptions.IgnoreCase);
    private static readonly Regex LoadRx = new(@"^(?:load|copy|import|bring)\s+(?:the\s+)?(.+?)\s+(?:into|to)\s+(?:the\s+)?(.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex StepRx = new(@"^(?:add|insert|filter|keep|remove|drop|exclude|derive|compute|calculate|rename|convert|clean|trim|dedupe|deduplicate|sort|order|group|aggregate|sum|count|total|pivot|unpivot|split|merge|limit|replace|fill|round|upper|lower|only|where|flag|mark|classify|summarise|summarize|extract)\b", RegexOptions.IgnoreCase);
    private static readonly Regex FileExt = new(@"\.(csv|tsv|txt|xlsx|xls|json|parquet|xml|avro)$", RegexOptions.IgnoreCase);
    private static readonly Regex ConnectRx = new(@"^(?:add|connect(?: to)?|new|create|register)\b.*\b(?:data source|source|connection|database|data|file|files|excel|csv|sql server|oracle|postgres|api)\b", RegexOptions.IgnoreCase);
    private static readonly Regex RunAllRx = new(@"^(?:run|start|execute|launch|refresh)\s+(?:the\s+)?(?:all|everything|the project|whole project|project|all pipelines|every pipeline|scenario\s+(.+))$", RegexOptions.IgnoreCase);
    private static readonly Regex ScenarioRx = new(@"^(?:create|make|new|set up|setup|build)\b.*\b(?:scenario|in parallel|parallel|run order|chain)\b", RegexOptions.IgnoreCase);
    private static readonly Regex TrainRx = new(@"^(?:train|build|fit|create)\b.*\bmodel\b|^predict\b|^classif|^automl\b", RegexOptions.IgnoreCase);
    private static readonly Regex TargetRx = new(@"(?:predict(?:ing)?|for|of|on)\s+(?:the\s+)?(?:column\s+)?([A-Za-z_][\w .-]*?)\s*$", RegexOptions.IgnoreCase);
    private static string Norm(string s) => Regex.Replace(s, @"[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
    private static readonly Regex ForecastRx = new(@"^forecast\b|\bforecast(?:ing)?\b.*\b(?:next|coming|future|months?|weeks?|days?)\b", RegexOptions.IgnoreCase);
    private static readonly Regex ProfileRx = new(@"^(?:profile|analy[sz]e|inspect|check the quality of|scan)\s+(?:the\s+)?(.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex ScheduleRx = new(@"^(?:schedule|run)\b.*\b(?:every|nightly|hourly|daily|weekly|at \d|each)\b", RegexOptions.IgnoreCase);
    private static readonly Regex QuickLoadRx = new(@"^(?:quick load|build (?:the |a )?warehouse|load everything|model the warehouse)", RegexOptions.IgnoreCase);
    private static readonly Regex PlanSplit = new(@"\s*(?:,|;|\bthen\b|\band then\b|\band\b|\bafter that\b)\s*", RegexOptions.IgnoreCase);
    private static readonly Regex PlanConnect = new(@"\b(?:connect|import|upload|add|bring in|load)\b.*?\b(?:file|files|csv|excel|sheet|database|table|tables|source|sources|api|data)\b|\b(?:my|the)\s+\w+\s+(?:file|table|data)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlanCombine = new(@"\b(?:combine|join|merge|match|link|union|lookup|enrich)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlanCompute = new(@"\b(?:calculate|compute|total|totals|sum|average|count|aggregate|group|monthly|weekly|daily|per\s+\w+|clean|dedupe|deduplicate|filter|remove|derive)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlanPublish = new(@"\b(?:dashboard|chart|report|publish|warehouse|save|store|export)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlanSchedule = new(@"\b(?:schedule|every|nightly|hourly|daily|weekly|monthly refresh|automat)\w*", RegexOptions.IgnoreCase);
    private static readonly Regex PlanPredict = new(@"\b(?:predict|forecast|model|classify|churn)\b", RegexOptions.IgnoreCase);
    private static readonly Regex HelpRx = new(@"^(?:help|\?|what can you do|what can i (?:say|ask|do)|hi|hello|hey)\b", RegexOptions.IgnoreCase);

    /// <summary>Ready-made commands for the page, so people see what the copilot can do before they type.</summary>
    public static IReadOnlyList<CopilotSuggestion> Suggest(CopilotPage page)
    {
        if (page.Route.Equals("/flow", StringComparison.OrdinalIgnoreCase))
            return [new("Explain this flow", "Explain this flow"), new("Why did a step fail?", "Why did this step fail?"), new("What feeds the selected box?", "What feeds this?"), new("Column impact", "What happens if I change the customer column?")];
        if (page.Route.Equals("/experiments", StringComparison.OrdinalIgnoreCase) && page.HasDataset)
        {
            var cols = (page.Columns ?? []).Take(3).Select(c => new CopilotSuggestion($"Predict {c}", $"Train a model to predict {c}")).ToList();
            if (page.ItemName is { Length: > 0 }) cols.Insert(0, new("Train now", "Train a model"));
            cols.Add(new("Help", "What can you do?"));
            return cols;
        }
        if ((page.InDesigner || page.PipelineId is not null) && page.CanEditPipeline)
        {
            var c = page.Columns ?? [];
            var measure = c.FirstOrDefault(x => Regex.IsMatch(x, "amount|total|price|revenue|qty|quantity|value|sales", RegexOptions.IgnoreCase)) ?? c.FirstOrDefault() ?? "Amount";
            var group = c.FirstOrDefault(x => Regex.IsMatch(x, "region|city|branch|country|category|status|type|emirate", RegexOptions.IgnoreCase)) ?? c.Skip(1).FirstOrDefault() ?? "Region";
            return
            [
                new("Keep only rows where…", $"Keep only rows where {measure} is greater than 0"),
                new("Add a column…", $"Add a column {measure}_with_vat with {measure} plus 5% VAT"),
                new("Remove duplicates", "Remove duplicate rows"),
                new("Total per…", $"Total {measure} per {group}"),
                new("Run this pipeline", $"Run {page.PipelineName ?? "this pipeline"}"),
            ];
        }
        return page.Route switch
        {
            "/projects" or "/projects/new" => [new("Create a project", "Create a new project"), new("Quick load", "Open quick load"), new("What can you do?", "help")],
            var r when r.StartsWith("/projects/", StringComparison.OrdinalIgnoreCase) =>
                [new("Add data", "Connect a new data source"), new("New pipeline", "Create a pipeline from "), new("Run everything", "Run all"), new("Train a model", "Train a model to predict "), new("Forecast", "Forecast the next 12 months of ")],
            "/pipelines" => [new("New pipeline", "Create a new pipeline"), new("Show runs", "Show runs"), new("Schedules", "Open schedules")],
            "/runs" => [new("Needs attention", "Open needs attention"), new("Open pipelines", "Open pipelines"), new("Freshness", "Open freshness")],
            _ => [new("Create a project", "Create a new project"), new("New pipeline", "Create a new pipeline"), new("Show runs", "Show runs"), new("What can you do?", "help")],
        };
    }

    public static string Help => "I can open any page (\"open runs\"), start a project (\"create a project called Sales\"), add data (\"connect a new data source\"), start a pipeline from a table " +
        "(\"create a pipeline from customers.csv that keeps active customers\"), run a pipeline or the whole project (\"run Customers load\", \"run all\"), " +
        "set up scenarios, schedules, models and forecasts (\"train a model to predict churn\", \"forecast the next 12 months of sales\"), and add steps to a pipeline from your words " +
        "(\"keep only rows where Amount > 0\") when one is open or chosen on the canvas. Every change is a draft you review before it is saved.";

    public async Task<CopilotReply> AskAsync(CopilotPage page, string command, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPlatform, ct);
        command = Text.Clean(command);
        if (command.Length == 0) throw new ValidationException("Say what you want to do.");
        if (command.Length > MaxCommand) throw new ValidationException($"Keep it under {MaxCommand} characters.");
        var canManage = RolePermissions.Has(user.Role, Permission.ManagePipelines);
        var canRun = RolePermissions.Has(user.Role, Permission.RunPipelines);
        var reply = await RouteAsync(page, command, canManage, canRun, ct);
        var s = await settings.GetAsync(ct);
        if (reply is not null && reply.Actions.Any(a => a.Kind == CopilotActionKind.DraftStep) && !s.Llm.IsConfigured)
            reply = new("Drafting a step from your words needs an LLM; an administrator can connect one in Admin › LLM Settings. Until then, add the step from the Steps list in the designer.", []);
        if (reply is null)
        {
            if (s.Llm.IsConfigured)
            {
                try { reply = await AskLlmAsync(page, command, canManage, canRun, s, ct); }
                catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { reply = new($"The LLM did not answer ({ex.Message}). {Help}", []); }
            }
            else reply = new("I did not understand that. " + Help + " An administrator can connect an LLM in Admin › LLM Settings so I understand more.", []);
        }
        await audit.WriteAsync(user.UserName, "copilot.ask", page.Route, $"\"{(command.Length > 120 ? command[..120] + "…" : command)}\" → {(reply.Actions.Count == 0 ? "answer" : string.Join(", ", reply.Actions.Select(a => a.Kind)))}{(reply.FromAi ? " (LLM)" : "")}", ct: ct);
        return reply;
    }

    /// <summary>
    /// A sentence that asks for several things ("connect my sales file, combine it with customers and calculate monthly totals")
    /// becomes a proposed plan: one numbered step per intent, each with the page that does it. Nothing is created or run from here.
    /// </summary>
    internal static CopilotReply? Plan(string cmd, bool canManage)
    {
        var parts = PlanSplit.Split(cmd).Where(x => x.Trim().Length > 2).ToList();
        if (parts.Count < 2) return null;
        var steps = new List<(string Text, CopilotAction? Action)>();
        bool has(Regex rx) => parts.Any(x => rx.IsMatch(x));
        if (has(PlanConnect)) steps.Add(("Connect the data: add the file, database or API as a data source (Quick load profiles it and builds the warehouse).", canManage ? new(CopilotActionKind.Navigate, "Add data", "/data-sources?new=1") : null));
        var prep = new List<string>();
        if (has(PlanCombine)) prep.Add("combine the tables with a Lookup or Union step");
        if (has(PlanCompute)) prep.Add("calculate the figures with Derive and Aggregate steps");
        if (prep.Count > 0)
        {
            var goal = string.Join(" and ", parts.Where(x => PlanCombine.IsMatch(x) || PlanCompute.IsMatch(x)).Select(x => x.Trim()));
            steps.Add(($"Prepare it in a pipeline: {string.Join(", then ", prep)}; every step shows a preview.", canManage ? new(CopilotActionKind.Navigate, "New pipeline", "/pipelines/new?goal=" + Uri.EscapeDataString(goal)) : null));
        }
        if (has(PlanPredict)) steps.Add(("Train a model on the prepared table under Experiments, or forecast a measure under Predictions.", new(CopilotActionKind.Navigate, "Experiments", "/experiments")));
        if (has(PlanPublish)) steps.Add(("Publish the result: the pipeline writes a warehouse table; build a dashboard or chart on it.", new(CopilotActionKind.Navigate, "Dashboards", "/dashboards")));
        if (has(PlanSchedule)) steps.Add(("Automate it: a schedule runs the pipeline on the timetable and Needs attention tells you when it fails.", canManage ? new(CopilotActionKind.Navigate, "Schedules", "/schedules") : null));
        if (steps.Count < 2) return null;
        var text = "Here is a plan; nothing runs until you do each step:\n" + string.Join("\n", steps.Select((st, i) => $"{i + 1}. {st.Text}"));
        if (!canManage) text += "\nCreating sources, pipelines and schedules needs the Data engineer role.";
        return new(text, steps.Where(st => st.Action is not null).Select(st => st.Action!).ToList());
    }

    /// <summary>Plain rules, no LLM. Null when nothing matched.</summary>
    internal async Task<CopilotReply?> RouteAsync(CopilotPage page, string command, bool canManage, bool canRun, CancellationToken ct)
    {
        var cmd = command.TrimEnd('.', '!', ' ');
        if (HelpRx.IsMatch(cmd)) return new(Help, []);
        if (Plan(cmd, canManage) is { } plan)
        {
            // Inside a project the whole plan can be done in one place: the guided workspace on the project overview reads the same
            // request, finds the tables it names and walks through connect, understand, prepare, publish, automate and monitor.
            if (canManage && (await projects.ScopeAsync(ct)).Focus is { } focus)
                return plan with
                {
                    Text = plan.Text + "\nOr do it all in one place: the guided workspace walks you through these stages with the real tables, and nothing is created until you approve it.",
                    Actions = [new(CopilotActionKind.Navigate, "Open the guided workspace", $"/projects/{focus}?guided={Uri.EscapeDataString(cmd)}"), .. plan.Actions],
                };
            return plan;
        }

        if (NewProjectRx.Match(cmd) is { Success: true } np)
        {
            if (!canManage) return new("Creating projects needs the Data engineer role.", []);
            var name = np.Groups[1].Success ? np.Groups[1].Value.Trim().Trim('"', '\'') : "";
            return new(name.Length > 0 ? $"Let's start the project '{name}': pick its data and I'll profile it and suggest a plan." : "Let's start a project: pick its data and I'll profile it and suggest a plan.",
                [new(CopilotActionKind.Navigate, "Start the project", "/projects/new" + (name.Length > 0 ? "?name=" + Uri.EscapeDataString(name) : ""))]);
        }

        if (QuickLoadRx.IsMatch(cmd)) return new("Quick load profiles the tables you tick, recommends a warehouse shape and builds the pipelines, keys, rules and run order.", [new(CopilotActionKind.Navigate, "Open Quick load", "/quick-load")]);
        if (ConnectRx.IsMatch(cmd) && !NewPipelineRx.IsMatch(cmd) && !TrainRx.IsMatch(cmd))
            return new("Let's add data: choose the kind of source (files, SQL Server, Oracle, Postgres, APIs…) and its details; it lands in the open project.", [new(CopilotActionKind.Navigate, "Add a data source", "/data-sources?new=1")]);
        if (RunAllRx.Match(cmd) is { Success: true } ra)
        {
            var all = await scenarios.ListAsync(ct);
            var focus = (await projects.ScopeAsync(ct)).Focus;
            var mine = all.Where(sc => focus is null || sc.ProjectId == focus).ToList();
            var needle = ra.Groups[1].Success ? ra.Groups[1].Value.Trim() : "";
            var named = needle.Length > 0 ? mine.FirstOrDefault(sc => sc.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)) : mine.Count == 1 ? mine[0] : null;
            if (!canRun) return new("Running needs the Operator or Data engineer role.", []);
            if (named is not null) return new($"Run the scenario '{named.Name}' now? It runs its pipelines in order.", [new(CopilotActionKind.RunScenario, $"Run {named.Name}", Id: named.Id), new(CopilotActionKind.Navigate, "Open scenarios", "/scenarios")]);
            if (mine.Count == 0) return new("There is no scenario yet. Quick load creates one with the right run order; or create one under Scenarios.", [new(CopilotActionKind.Navigate, "Open scenarios", "/scenarios"), new(CopilotActionKind.Navigate, "Quick load", "/quick-load")]);
            return new($"Which scenario? {string.Join(", ", mine.Take(6).Select(sc => sc.Name))}. Say \"run scenario <name>\".", mine.Take(4).Select(sc => new CopilotAction(CopilotActionKind.RunScenario, $"Run {sc.Name}", Id: sc.Id)).ToList());
        }
        if (ScenarioRx.IsMatch(cmd) && canManage)
            return new("Scenarios run pipelines in order, in parallel branches, or when another finishes. Create one under Scenarios: pick the pipelines, their order and the timetable.", [new(CopilotActionKind.Navigate, "Open scenarios", "/scenarios")]);
        if (ScheduleRx.IsMatch(cmd) && canManage && !RunRx.IsMatch(cmd.Split(' ')[0] + " x"))
            return new("Timetables live under Schedules: choose the pipeline or scenario, then nightly, hourly, a cron, or a calendar.", [new(CopilotActionKind.Navigate, "Open schedules", "/schedules")]);
        if (ForecastRx.IsMatch(cmd))
            return new("Predictions forecasts a measure over time with a confidence band: choose the table, the date column and the measure.", [new(CopilotActionKind.Navigate, "Open predictions", "/predictions")]);
        if (TrainRx.IsMatch(cmd))
        {
            if (page.Route.Equals("/experiments", StringComparison.OrdinalIgnoreCase))
            {
                if (!canManage) return new("Training models needs the Data engineer role.", []);
                var target = TargetRx.Match(cmd) is { Success: true } tm ? tm.Groups[1].Value.Trim().Trim('"', '\'', '`') : "";
                if (!page.HasDataset)
                    return new(target.Length > 0 ? $"Choose the dataset first (the connection and table above), then I'll set up the experiment predicting '{target}'." : "Choose the dataset first (the connection and table above), then tell me which column to predict.", []);
                var cols = page.Columns ?? [];
                var table = page.DatasetPath!;
                if (target.Length == 0)
                {
                    if (page.ItemName is { Length: > 0 } ex)
                        return new($"Train '{ex}' now? AutoML tries several algorithms on {table} with the features chosen on the page.", [new(CopilotActionKind.PageAction, "Train now", Text: "automl")]);
                    return new($"Which column of {table} should the model predict? {string.Join(", ", cols.Take(8))}{(cols.Count > 8 ? "…" : "")}.",
                        cols.Take(4).Select(c => new CopilotAction(CopilotActionKind.PageAction, $"Predict {c}", Text: "target:" + c)).ToList());
                }
                var col = cols.FirstOrDefault(c => string.Equals(c, target, StringComparison.OrdinalIgnoreCase))
                    ?? cols.FirstOrDefault(c => Norm(c) == Norm(target))
                    ?? cols.FirstOrDefault(c => c.Contains(target, StringComparison.OrdinalIgnoreCase));
                if (col is null)
                    return new($"'{target}' is not a column of {table}. Its columns: {string.Join(", ", cols.Take(10))}{(cols.Count > 10 ? "…" : "")}.",
                        cols.Take(4).Select(c => new CopilotAction(CopilotActionKind.PageAction, $"Predict {c}", Text: "target:" + c)).ToList());
                return new($"Set up an experiment on {table} predicting '{col}'? I'll create it and you can train it from the page.", [new(CopilotActionKind.PageAction, $"Predict {col}", Text: "target:" + col)]);
            }
            return new("Experiments trains and compares models (AutoML): choose the table and the column to predict; the best model can then score rows inside a pipeline.", [new(CopilotActionKind.Navigate, "Open experiments", "/experiments")]);
        }
        if (ProfileRx.Match(cmd) is { Success: true } pr && !NavigateRx.IsMatch(cmd))
        {
            var item = await FindObjectAsync(pr.Groups[1].Value, ct);
            return item is null ? new("Profiling scans a table or file: columns, types, empty values, duplicates and relationships.", [new(CopilotActionKind.Navigate, "Open profiling", "/profiling")])
                : new($"Opening the catalog page of {item.Value.ObjectPath}, with its profile, quality and lineage.", [new(CopilotActionKind.Navigate, $"Open {item.Value.ObjectPath}", $"/catalog/item?c={item.Value.ConnectionId}&o={Uri.EscapeDataString(item.Value.ObjectPath)}")]);
        }

        if (NavigateRx.Match(cmd) is { Success: true } nav)
        {
            var what = nav.Groups[1].Value.Trim();
            if (FindPage(what) is { } p) return new($"Opening {p.Name}.", [new(CopilotActionKind.Navigate, $"Open {p.Name}", p.Route)]);
            var pipeline = await FindPipelineAsync(Regex.Replace(what, @"^(?:the\s+)?pipeline\s+", "", RegexOptions.IgnoreCase), ct);
            if (pipeline is not null) return new($"Opening the pipeline '{pipeline.Name}'.", [new(CopilotActionKind.Navigate, $"Open {pipeline.Name}", $"/pipelines/{pipeline.Id}")]);
            return new($"I don't know a page or pipeline called '{what}'. Pages I can open: {string.Join(", ", Pages.Select(x => x.Name))}.", []);
        }

        if (LoadRx.Match(cmd) is { Success: true } load && canManage)
            return await StartPipelineAsync(load.Groups[1].Value, $"Load {load.Groups[1].Value} into {load.Groups[2].Value}.", ct);

        if (NewPipelineRx.Match(cmd) is { Success: true } npl)
        {
            if (!canManage) return new("Creating pipelines needs the Data engineer role.", []);
            var source = npl.Groups[1].Success ? npl.Groups[1].Value.Trim() : "";
            var goal = npl.Groups[2].Success ? npl.Groups[2].Value.Trim() : "";
            if (source.Length > 0) return await StartPipelineAsync(source, goal.Length > 0 ? $"Load {source} and {goal}." : "", ct);
            return new("Opening the designer. Choose the source table, then describe the result in Build with AI, or tell me here: \"create a pipeline from <table> that <goal>\".",
                [new(CopilotActionKind.Navigate, "New pipeline", "/pipelines/new" + (goal.Length > 0 ? "?goal=" + Uri.EscapeDataString(goal) : ""))]);
        }

        if (RunRx.Match(cmd) is { Success: true } run)
        {
            var name = run.Groups[1].Value.Trim();
            if (name.Equals("this pipeline", StringComparison.OrdinalIgnoreCase) || name.Equals("this", StringComparison.OrdinalIgnoreCase) || name.Equals("it", StringComparison.OrdinalIgnoreCase))
            {
                if (page.PipelineId is not { } pid) return new("Open a pipeline first, then say \"run this pipeline\".", []);
                return RunReply(pid, page.PipelineName ?? "this pipeline", canRun);
            }
            var pipeline = await FindPipelineAsync(name, ct);
            if (pipeline is not null) return RunReply(pipeline.Id, pipeline.Name, canRun);
            if (page.CanEditPipeline && canManage && page.PipelineId is not null) return StepReply(page, cmd);
            return new($"I can't find a pipeline called '{name}'.", [new(CopilotActionKind.Navigate, "Open pipelines", "/pipelines")]);
        }

        if (page.CanEditPipeline && canManage && page.PipelineId is not null && StepRx.IsMatch(cmd)) return StepReply(page, cmd);
        return null;
    }

    private static CopilotReply RunReply(Guid id, string name, bool canRun) => canRun
        ? new($"Run '{name}' now?", [new(CopilotActionKind.RunPipeline, $"Run {name}", Id: id), new(CopilotActionKind.Navigate, "Open it first", $"/pipelines/{id}")])
        : new("Running pipelines needs the Operator or Data engineer role.", []);

    /// <summary>In the designer the step is drafted in place; from the canvas the designer opens with the instruction and drafts it there.</summary>
    private static CopilotReply StepReply(CopilotPage page, string instruction) => page.InDesigner
        ? new("I'll draft that as a step in this pipeline. You review it before saving.", [new(CopilotActionKind.DraftStep, "Draft the step", Text: instruction)])
        : new($"I'll open '{page.PipelineName ?? "the pipeline"}' in the designer and draft that step there; you review it before saving.",
            [new(CopilotActionKind.Navigate, "Open and draft", $"/pipelines/{page.PipelineId}?step={Uri.EscapeDataString(instruction)}")]);

    private async Task<CopilotReply> StartPipelineAsync(string source, string goal, CancellationToken ct)
    {
        var item = await FindObjectAsync(source, ct);
        if (item is null)
            return new($"I can't find a table or file called '{source}' in the catalog. Open the designer and choose the source there.",
                [new(CopilotActionKind.Navigate, "New pipeline", "/pipelines/new" + (goal.Length > 0 ? "?goal=" + Uri.EscapeDataString(goal) : ""))]);
        var url = $"/pipelines/new?c={item.Value.ConnectionId}&o={Uri.EscapeDataString(item.Value.ObjectPath)}" + (goal.Length > 0 ? "&goal=" + Uri.EscapeDataString(goal) + "&auto=1" : "");
        return new(goal.Length > 0 ? $"I'll open the designer on {item.Value.ObjectPath} ({item.Value.ConnectionName}) and draft the pipeline from your goal. Review the draft, pick a destination, then save."
                                   : $"I'll open the designer on {item.Value.ObjectPath} ({item.Value.ConnectionName}). Describe the result in Build with AI.",
            [new(CopilotActionKind.DraftPipeline, "Open the designer", url)]);
    }

    public static (string Name, string Route)? FindPage(string what)
    {
        var w = Regex.Replace(what.Trim().ToLowerInvariant(), @"\s+", " ");
        foreach (var p in Pages.OrderByDescending(p => p.Name.Length))
            if (p.Name.Equals(w, StringComparison.OrdinalIgnoreCase) || p.Aka.Contains(w)) return (p.Name, p.Route);
        foreach (var p in Pages.OrderByDescending(p => p.Name.Length))
            if (w.Contains(p.Name.ToLowerInvariant()) || p.Aka.Any(a => w.Contains(a))) return (p.Name, p.Route);
        return null;
    }

    private async Task<PipelineDefinition?> FindPipelineAsync(string name, CancellationToken ct)
    {
        // "the orders pipeline", "Load Stg_orders", "orders": filler words go, then the name, the target table, then every word.
        var n = Regex.Replace(name.Trim().Trim('"', '\''), @"\b(?:the|pipeline|load)\b", " ", RegexOptions.IgnoreCase).Trim();
        if (n.Length == 0) return null;
        var all = (await pipelines.ListAsync(ct)).Select(s => s.Pipeline).ToList();
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return all.FirstOrDefault(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => p.Name.Contains(n, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => p.Target.Table.Equals(n, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => p.Target.Table.Contains(n, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => words.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Target.Table.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<(Guid ConnectionId, string ConnectionName, string ObjectPath)?> FindObjectAsync(string name, CancellationToken ct)
    {
        var n = name.Trim().Trim('"', '\'');
        if (n.Length == 0) return null;
        var items = await catalog.ListAsync(ct);
        // "cars.csv" and "files/cars.csv" → cars; "[dbo].[Orders]" and "dbo.Orders" → Orders.
        static string Leaf(string path)
        {
            var p = path.Replace('\\', '/').Split('/').Last().Replace("[", "").Replace("]", "");
            if (FileExt.Match(p) is { Success: true } m) p = p[..m.Index];
            return p.Split('.').Last();
        }
        var hit = items.FirstOrDefault(i => i.ObjectPath.Equals(n, StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(i => Leaf(i.ObjectPath).Equals(Leaf(n), StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(i => i.ObjectPath.Contains(n, StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(i => $"{i.ConnectionName} {i.ObjectPath}".Contains(n, StringComparison.OrdinalIgnoreCase));
        return hit is null ? null : (hit.ConnectionId, hit.ConnectionName, hit.ObjectPath);
    }

    // ------------------------------------------------------------------ LLM

    public const string SystemPrompt = """
        You are the copilot of an ETL tool. The person types what they want; you choose ONE action from this list and answer with ONE JSON object only, no prose, no code fences:
        { "action": "navigate|draft_pipeline|draft_step|run_pipeline|answer", "page": "page name from the list, for navigate", "pipeline": "pipeline name, for run_pipeline",
          "object": "table or file name from the list, for draft_pipeline", "goal": "what the pipeline should do, for draft_pipeline", "instruction": "what the step should do, for draft_step",
          "text": "one or two plain sentences to show the person" }
        Rules: navigate only to a listed page; run_pipeline and draft_pipeline only with listed names; draft_step only when a pipeline is open or chosen (the request says so) and the person asks to change rows or columns.
        Never write SQL or code. If the request is a question or nothing fits, use "answer" and say briefly what you can do instead.
        """;

    private async Task<CopilotReply> AskLlmAsync(CopilotPage page, string command, bool canManage, bool canRun, PlatformSettings s, CancellationToken ct)
    {
        var endpoint = GenAi.LlmEndpoints.For(s, null, secrets);
        var names = (await pipelines.ListAsync(ct)).Select(p => p.Pipeline.Name).Take(60).ToList();
        var objects = (await catalog.ListAsync(ct)).Select(i => i.ObjectPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(60).ToList();
        var prompt = $"""
            Request: {command}
            Current page: {page.Route}{(page.HasDataset ? $" (dataset chosen: {page.DatasetPath}; columns: {string.Join(", ", (page.Columns ?? []).Take(40))})" : "")}{(page.PipelineId is not null ? $" ({(page.InDesigner ? "pipeline designer" : "pipeline chosen on the canvas")}{(page.PipelineName is { Length: > 0 } pn ? $", pipeline '{pn}'" : "")}; columns: {string.Join(", ", (page.Columns ?? []).Take(40))})" : "")}
            Pages: {string.Join(", ", Pages.Select(p => p.Name))}
            Pipelines: {(names.Count == 0 ? "(none)" : string.Join(", ", names))}
            Tables and files: {(objects.Count == 0 ? "(none)" : string.Join(", ", objects))}
            """;
        string raw;
        using (GenAi.LlmPurpose.Begin("copilot")) raw = await chat.CompleteAsync(endpoint, SystemPrompt, prompt, ct);
        return await InterpretAsync(page, raw, canManage, canRun, ct);
    }

    /// <summary>Turns the LLM's choice into checked actions; anything it names that does not exist becomes a plain answer.</summary>
    internal async Task<CopilotReply> InterpretAsync(CopilotPage page, string raw, bool canManage, bool canRun, CancellationToken ct)
    {
        var start = raw.IndexOf('{'); var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return new(raw.Trim().Length > 0 && raw.Length < 400 ? raw.Trim() : Help, [], true);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw[start..(end + 1)]); } catch (JsonException) { return new(Help, [], true); }
        using (doc)
        {
            var root = doc.RootElement;
            string Get(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            var text = Get("text");
            switch (Get("action").ToLowerInvariant())
            {
                case "navigate":
                    if (FindPage(Get("page")) is { } p) return new(text.Length > 0 ? text : $"Opening {p.Name}.", [new(CopilotActionKind.Navigate, $"Open {p.Name}", p.Route)], true);
                    break;
                case "run_pipeline":
                    if (await FindPipelineAsync(Get("pipeline"), ct) is { } pl) return RunReply(pl.Id, pl.Name, canRun) with { FromAi = true };
                    break;
                case "draft_pipeline":
                    if (!canManage) return new("Creating pipelines needs the Data engineer role.", [], true);
                    return (await StartPipelineAsync(Get("object"), Get("goal"), ct)) with { FromAi = true };
                case "draft_step":
                    if (page.PipelineId is not null && page.CanEditPipeline && canManage && Get("instruction").Length > 0) return StepReply(page, Get("instruction")) with { FromAi = true };
                    if (page.PipelineId is null) return new((text.Length > 0 ? text + " " : "") + "Open a pipeline in the designer first, then ask me to add the step.", [new(CopilotActionKind.Navigate, "Open pipelines", "/pipelines")], true);
                    break;
            }
            return new(text.Length > 0 ? text : Help, [], true);
        }
    }
}
