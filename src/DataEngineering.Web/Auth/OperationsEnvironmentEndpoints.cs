using DataEngineering.Application;
using DataEngineering.Application.Platform;
using DataEngineering.Application.Security;
using DataEngineering.Application.Operations;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record SmtpInput(SmtpSettings Settings, string? NewPassword, bool ClearPassword);
    internal sealed record TestMailInput(string To);

    private static void MapEnvironment(RouteGroupBuilder ops)
    {
        ops.MapGet("/organization", async (SettingsAppService service, UserAppService users, BiCatalogService bi, CancellationToken ct) =>
        {
            var s = (await service.GetAsync(ct)).Settings;
            var people = await users.ListAsync(ct);
            var status = await bi.StatusAsync(ct);
            return new { s.Organization, s.Application.TimeZone, s.Application.EnvironmentName, s.Application.PublicUrl,
                Users = people.Count(u => !u.IsDisabled), Admins = people.Count(u => !u.IsDisabled && u.Role == AppRole.Administrator),
                Languages = UiLanguages.All.Select(l => new { l.Code, l.NativeName, l.Available }), OrganizationSettings.DateFormats,
                WeekStarts = Enum.GetValues<WeekStart>().Select(w => new { Value = (int)w, Name = w.ToString() }),
                Key = new { status.IsSet, status.Hint, status.CreatedBy, status.CreatedAt, status.LastUsedAt } };
        });
        ops.MapPut("/organization", async (OrganizationSettings input, SettingsAppService service, CancellationToken ct) =>
        {
            await service.SaveOrganizationAsync(input, ct);
            return Results.NoContent();
        });
        ops.MapGet("/organization/calendar", async (DateOnly date, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManageSettings, ct);
            var at = date.ToDateTime(TimeOnly.MinValue);
            return new { Holiday = GulfCalendar.HolidayName(at), Weekend = GulfCalendar.IsWeekend(at) };
        });
        ops.MapPost("/organization/catalog-key", async (HttpContext http, BiCatalogService bi, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return new { Key = await bi.CreateKeyAsync(ct) };
        });
        ops.MapDelete("/organization/catalog-key", async (BiCatalogService bi, CancellationToken ct) =>
        {
            await bi.RevokeKeyAsync(ct);
            return Results.NoContent();
        });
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

