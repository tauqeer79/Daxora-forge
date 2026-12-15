using DataEngineering.Application;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace DataEngineering.Web.Auth;

/// <summary>
/// Picks the tenant for each HTTP request from its host name (de.tenants.host); unknown hosts use "default".
/// On-premises installs never register hosts, so everything runs as the single default tenant.
/// </summary>
public sealed class TenantMiddleware(RequestDelegate next)
{
    public const string ItemKey = "de.tenant";

    public async Task InvokeAsync(HttpContext http, ITenantDirectory tenants)
    {
        var tenant = await tenants.ResolveHostAsync(http.Request.Host.Host, http.RequestAborted) ?? TenantContext.Default;
        http.Items[ItemKey] = tenant;
        using (TenantContext.Use(tenant)) await next(http);
    }
}

/// <summary>
/// Blazor Server circuits outlive the request that opened them, so the tenant is captured when the circuit starts
/// and re-applied to every inbound event (clicks, form changes, JS calls) on that circuit.
/// </summary>
public sealed class TenantCircuitHandler(IHttpContextAccessor http) : CircuitHandler
{
    private readonly string _tenant = http.HttpContext?.Items[TenantMiddleware.ItemKey] as string ?? TenantContext.Default;

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next) =>
        async context => { using (TenantContext.Use(_tenant)) await next(context); };
}
