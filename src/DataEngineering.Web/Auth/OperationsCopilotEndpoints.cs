using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record CopilotInput(CopilotPage Page, string Command);
    internal sealed record FlowInput(string Question, string? SelectedId);
    private sealed record CopilotApprovedAction(CopilotActionKind Kind, Guid TargetId, Guid? Focus);
    private sealed record CopilotButton(string Kind, string Label, string? Url = null, string? Text = null, Guid? Ticket = null);

    private static void MapCopilotScreens(RouteGroupBuilder ops)
    {
        ops.MapPost("/copilot/suggestions", async (CopilotPage input, AccessGuard guard, PipelineAppService pipelines, ConnectionAppService connections, ProjectService projects, CancellationToken ct) =>
        {
            var page = await ResolveCopilotPage(input, guard, pipelines, connections, projects, ct);
            return new { Suggestions = CopilotService.Suggest(page), Where = page.PipelineName ?? page.DatasetPath ??
                CopilotService.Pages.FirstOrDefault(p => p.Route.Equals(page.Route, StringComparison.OrdinalIgnoreCase)).Name ?? "" };
        });
        ops.MapPost("/copilot/ask", async (CopilotInput input, CopilotService copilot, AccessGuard guard,
            PipelineAppService pipelines, ConnectionAppService connections, ProjectService projects, ISharedState shared, CancellationToken ct) =>
        {
            var person = await guard.RequireAsync(Permission.ViewPlatform, ct);
            var page = await ResolveCopilotPage(input.Page, guard, pipelines, connections, projects, ct);
            var reply = await copilot.AskAsync(page, input.Command, ct);
            var buttons = new List<CopilotButton>();
            foreach (var a in reply.Actions)
            {
                Guid? ticket = null;
                if (a.Kind is CopilotActionKind.RunPipeline or CopilotActionKind.RunScenario)
                {
                    if (a.Id is not {} target) continue;
                    ticket = Guid.NewGuid();
                    var entry = new CopilotApprovedAction(a.Kind, target, (await projects.ScopeAsync(ct)).Focus);
                    await shared.SetAsync(CopilotTicket(person.Id, ticket.Value), JsonSerializer.Serialize(entry), TimeSpan.FromMinutes(10), ct);
                }
                buttons.Add(new(a.Kind.ToString(), a.Label, a.Url, a.Text, ticket));
            }
            return new { reply.Text, Actions = buttons, reply.FromAi };
        });
        ops.MapPost("/copilot/confirm/{ticket:guid}", async (Guid ticket, AccessGuard guard, ISharedState shared,
            ProjectService projects, RunAppService runs, ScenarioAppService scenarios, CancellationToken ct) =>
        {
            var person = await guard.RequireAsync(Permission.RunPipelines, ct);
            var json = await shared.TakeAsync(CopilotTicket(person.Id, ticket), ct);
            if (json is null) throw new ValidationException("This confirmation expired or was already used. Ask again to start a new run.");
            var a = JsonSerializer.Deserialize<CopilotApprovedAction>(json)!;
            if ((await projects.ScopeAsync(ct)).Focus != a.Focus) throw new ValidationException("The selected project changed. Ask again in this project.");
            if (a.Kind == CopilotActionKind.RunScenario)
            {
                var scenario = await scenarios.RunNowAsync(a.TargetId, ct, ticket);
                return new { Text = $"Scenario '{scenario.Name}' started.", Actions = new[] { new CopilotButton("Navigate", "Open scenarios", "/scenarios"), new CopilotButton("Navigate", "Open runs", "/runs") } };
            }
            var run = await runs.RunNowAsync(a.TargetId, ct);
            return new { Text = run.Warning is {} warn ? $"Run started ({warn})." : "Run started.", Actions = new[] { new CopilotButton("Navigate", "Open the run", $"/runs/{run.Run.Id}") } };
        });
        ops.MapPost("/copilot/flow", async (FlowInput input, FlowExplainer flow, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ViewPipelines, ct);
            var reply = await flow.AnswerAsync(input.Question, input.SelectedId, ct);
            return new { Text = reply is null ? null : string.Join("\n", reply.Select(p => UiText.Server(UiText.Sentence(p)))) };
        });
    }

    private static string CopilotTicket(Guid user, Guid ticket) => $"react-copilot:{user:N}:{ticket:N}";
    private static async Task<CopilotPage> ResolveCopilotPage(CopilotPage input, AccessGuard guard, PipelineAppService pipelines, ConnectionAppService connections, ProjectService projects, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ViewPlatform, ct);
        if (string.IsNullOrEmpty(input.Route) || input.Route.Length > 256 || !input.Route.StartsWith('/') || input.Route.StartsWith("//") || input.Route.Contains((char)92))
            throw new ValidationException("Invalid application route.");
        if (input.Columns?.Count > 2000 || input.Columns?.Any(c => c.Length > 512) == true || input.DatasetPath?.Length > 1024 || input.ItemName?.Length > 256)
            throw new ValidationException("Page context exceeds its supported size.");
        var canEdit = RolePermissions.Has(user.Role, Permission.ManagePipelines) && input.CanEditPipeline;
        string? name = null;
        if (input.PipelineId is {} id)
        {
            var pipeline = await pipelines.GetAsync(id, ct);
            name = pipeline.Name;
            canEdit &= (await projects.ScopeAsync(ct)).CanEdit(pipeline.ProjectId);
        }
        if (input.DatasetConnection is {} conn) await connections.GetAsync(conn, ct);
        return input with { PipelineName = name, CanEditPipeline = canEdit };
    }
}

