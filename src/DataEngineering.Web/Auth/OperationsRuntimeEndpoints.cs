using DataEngineering.Application;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record AgentInput(string Name, string Pool, string? Target, string? ControlUrl, string? OutputRoot);
    internal sealed record AgentDrainInput(bool Paused);
    internal sealed record AgentPoolInput(string Pool);

    private static void MapRuntimeScreens(RouteGroupBuilder ops)
    {
        ops.MapGet("/runtime", async (SettingsAppService settings, AgentAppService agents, AgentPackageService packages, WebInstanceService web, StorageInfo storage, RunAppService runs, AccessGuard guard, CancellationToken ct) =>
        {
            var s = (await settings.GetAsync(ct)).Settings;
            var availability = packages.Availability();
            var actor = await guard.RequireAsync(Permission.ViewPlatform, ct);
            object? queue = null;
            if (RolePermissions.Has(actor.Role, Permission.ViewPipelines))
            {
                async Task<int> Count(RunStatus state) => (await runs.HistoryPageAsync(null, state, null, 0, 1, ct)).Total;
                var active = await runs.HistoryPageAsync(null, RunStatus.Running, null, 0, 25, ct);
                queue = new { Queued = await Count(RunStatus.Queued), Running = active.Total,
                    Succeeded = await Count(RunStatus.Succeeded), Failed = await Count(RunStatus.Failed),
                    Jobs = active.Items.Select(r => new { r.Id, r.PipelineName, r.AgentName }) };
            }
            return new { Queue = queue, s.Runtime, s.Python, s.Application,
                Environments = ApplicationSettings.Environments, Zones = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id),
                PackageAvailable = availability.Ok, PackageReason = availability.Reason, StorageProvider = storage.Provider,
                Targets = Enum.GetValues<AgentTarget>().Select(v => new { Name = v.ToString(), OutputRoot = AgentPackageService.DefaultOutputRoot(v, "agent") }),
                Agents = (await agents.ListAsync(ct)).Select(a => new { a.Id, a.Name, a.CreatedBy, a.CreatedAt, a.Version, a.Host, a.Os,
                    a.IsOnline, a.IsRevoked, a.Pool, a.CanTrain, a.Draining, a.ActiveRuns, a.Slots, a.WorkingSetMiB, a.CpuPercent, a.LastSeenAt, a.TokenHint }), Web = await web.ListAsync(ct) };
        });
        ops.MapPut("/runtime", async (RuntimeSettings input, SettingsAppService settings, CancellationToken ct) =>
        {
            await settings.SaveRuntimeAsync(input, ct);
            return Results.NoContent();
        });
        ops.MapPut("/runtime/python", async (PythonSettings input, SettingsAppService settings, CancellationToken ct) =>
        {
            await settings.SavePythonAsync(input, ct);
            return Results.NoContent();
        });
        ops.MapPost("/runtime/python/test", async (PythonSettings input, SettingsAppService settings, CancellationToken ct) =>
            await settings.TestPythonAsync(input, ct));
        ops.MapPut("/runtime/environment", async (ApplicationSettings input, SettingsAppService settings, CancellationToken ct) =>
        {
            await settings.SaveApplicationAsync(input, ct);
            return Results.NoContent();
        });
        ops.MapPut("/runtime/agents/{id:guid}/pool", async (Guid id, AgentPoolInput input, AgentAppService service, CancellationToken ct) =>
        {
            await service.SetPoolAsync(id, input.Pool, ct);
            return Results.NoContent();
        });
        ops.MapPut("/runtime/agents/{id:guid}/drain", async (Guid id, AgentDrainInput input, AgentAppService service, CancellationToken ct) =>
        {
            await service.DrainAsync(id, input.Paused, ct);
            return Results.NoContent();
        });
        ops.MapDelete("/runtime/agents/{id:guid}", async (Guid id, AgentAppService service, CancellationToken ct) =>
        {
            await service.RevokeAsync(id, ct);
            return Results.NoContent();
        });
        ops.MapPost("/runtime/agents", async (AgentInput input, HttpContext http, AgentAppService agents, AgentPackageService packages, AccessGuard guard, CancellationToken ct) =>
        {
            var user = await guard.RequireAsync(Permission.ManageAgents, ct);
            http.Response.Headers.CacheControl = "no-store";
            var target = AgentTarget.Windows;
            var packaged = !string.IsNullOrEmpty(input.Target);
            if (packaged)
            {
                if (!Enum.TryParse(input.Target, true, out target) || !Enum.IsDefined(target))
                    throw new ValidationException("Choose Windows, Linux or Docker.");
                if (!Uri.TryCreate(input.ControlUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback) || uri.UserInfo.Length > 0)
                    throw new ValidationException("Choose an HTTPS control plane address or HTTP on localhost.");
                var availability = packages.Availability();
                if (!availability.Ok) throw new ValidationException(availability.Reason);
            }
            var registration = await agents.RegisterAsync(input.Name, ct);
            try
            {
                if (!string.IsNullOrWhiteSpace(input.Pool)) await agents.SetPoolAsync(registration.Agent.Id, input.Pool, ct);
                if (!packaged) return Results.Ok(new { registration.Agent.Id, registration.Agent.Name, registration.Token });
                var output = string.IsNullOrWhiteSpace(input.OutputRoot) || input.OutputRoot == AgentPackageService.DefaultOutputRoot(target, "agent")
                    ? AgentPackageService.DefaultOutputRoot(target, registration.Agent.Name) : input.OutputRoot.Trim();
                var ticket = await packages.CreateTicketAsync(registration.Agent.Name, registration.Token, input.ControlUrl!.Trim(), output, user.UserName, target);
                return Results.Ok(new { registration.Agent.Id, Download = "/admin/agent-package/" + ticket });
            }
            catch
            {
                await agents.RevokeAsync(registration.Agent.Id, CancellationToken.None);
                throw;
            }
        });
    }
}
