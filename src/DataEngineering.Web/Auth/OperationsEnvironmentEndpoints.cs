using DataEngineering.Application;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record SmtpInput(SmtpSettings Settings, string? NewPassword, bool ClearPassword);
    internal sealed record TestMailInput(string To);

    private static void MapEnvironment(RouteGroupBuilder ops)
    {
        ops.MapGet("/diagnostics", (HttpContext http) => new { CanRun = http.User.Can(Permission.RunDiagnostics) });
        ops.MapPost("/diagnostics", async (DiagnosticsService service, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var r = await service.RunAsync(ct);
            return new { r.GeneratedAt, GeneratedDisplay = clock.Format(r.GeneratedAt), clock.Zone, r.GeneratedBy,
                r.CorrelationId, r.Environment, r.Version, r.Host,
                Checks = r.Checks.Select(c => new { c.Category, c.Name, Status = c.Status.ToString(), c.Message, c.ElapsedMs }),
                RecentFailures = r.RecentFailures.Select(f => new { f.At, When = clock.Format(f.At), f.Target, f.Action, f.Actor, f.Details, f.CorrelationId }) };
        });
        ops.MapGet("/email", async (SettingsAppService service, CancellationToken ct) =>
        {
            var settings = await service.GetAsync(ct);
            var s = settings.Settings.Smtp;
            return new { settings.HasSmtpPassword, Settings = new { s.Host, s.Port, s.UseTls, s.UserName, s.FromAddress, s.FromName, s.Recipients,
                s.NotifyOnFailure, s.NotifyAfterRetries, s.NotifyOnSchemaDrift, s.NotifyOnSuccess, s.NotifyOnQualityThreshold,
                s.NotifyOnRuntimeOffline, s.DailySummary, s.DailySummaryHour } };
        });
        ops.MapPut("/email", async (SmtpInput input, SettingsAppService service, CancellationToken ct) =>
        {
            await service.SaveSmtpAsync(input.Settings, input.NewPassword, input.ClearPassword, ct);
            return Results.NoContent();
        });
        ops.MapPost("/email/test", async (TestMailInput input, SettingsAppService service, CancellationToken ct) =>
            await service.SendTestEmailAsync(input.To, ct));
    }
}
