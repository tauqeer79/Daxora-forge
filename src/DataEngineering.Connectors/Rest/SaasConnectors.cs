using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>
/// A business application with a ready-made connection form: the person enters the address, credentials and the objects
/// to load; this fills in the API's base URL, authentication, paging, record location and incremental filter, and the REST
/// (or OData) engine does the reading. Every request still goes through the engine's host checks, retries and rate limits.
/// </summary>
public abstract class SaasConnector : IConnector, ISourceConnector
{
    protected static readonly RestConnector RestEngine = new();
    protected static readonly ODataConnector ODataEngine = new();
    public const string Category = "Business app";

    public abstract ConnectorDescriptor Descriptor { get; }
    protected abstract string[] DefaultObjects { get; }

    /// <summary>The engine's settings for one object; the filter column is known when a pipeline reads incrementally.</summary>
    protected abstract Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct);

    protected virtual ISourceConnector Engine => RestEngine;

    public virtual IReadOnlyList<string> Objects(ConnectorContext c)
    {
        var list = c.Get("objects").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(o => o.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var o in list)
            if (!Regex.IsMatch(o, "^[A-Za-z][A-Za-z0-9_]{0,79}$")) throw new ArgumentException($"'{o}' is not a valid object name (letters, digits and underscores).");
        return list.Count > 0 ? list : DefaultObjects;
    }

    protected static ConnectorContext Inner(ConnectorContext c, Dictionary<string, string> settings) => new(settings, c.Secret, c.Timeout);

    /// <summary>The engine's context; a connector whose secret holds several values hands the engine the right one.</summary>
    protected virtual ConnectorContext InnerFor(ConnectorContext c, Dictionary<string, string> settings) => Inner(c, settings);

    protected static string Https(ConnectorContext c, string key, string label, string? suffixHint = null)
    {
        var v = c.Get(key).Trim().TrimEnd('/');
        if (v.Length == 0) throw new ArgumentException($"Enter the {label}.");
        if (!v.Contains("://")) v = "https://" + v;
        // Plain http only for a server on this machine (development and tests); credentials never travel unencrypted.
        if (!Uri.TryCreate(v, UriKind.Absolute, out var u) || !(u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback) || u.Host.Length == 0)
            throw new ArgumentException($"The {label} must be an https address{(suffixHint is null ? "" : $" such as {suffixHint}")}.");
        return u.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>Fixed API address; "apiBaseUrl" (not on the form) points it at a regional endpoint or a test server.</summary>
    protected static string ApiBase(ConnectorContext c, string standard) =>
        c.Get("apiBaseUrl").Length > 0 ? Https(c, "apiBaseUrl", "API address") + "/" + new Uri(standard).AbsolutePath.TrimStart('/') : standard;

    protected static string Column(string? filterColumn) =>
        filterColumn is { Length: > 0 } f && Regex.IsMatch(f, "^[A-Za-z_][A-Za-z0-9_.]{0,127}$") ? f : "";

    public virtual async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var first = Objects(context)[0];
        var r = await ((IConnector)Engine).TestAsync(InnerFor(context, await SettingsAsync(context, first, null, ct)), ct);
        return r with { Message = r.Message.Replace("Endpoint '", "Object '") };
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct) =>
        Task.FromResult(new DiscoveryResult(Objects(context).Select(o => new CatalogObject(o, o, "Object", Descriptor.DisplayName, null, null)).ToList(), false,
            "Objects come from the connection's list; columns are read from the first records."));

    public virtual async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException($"{Descriptor.DisplayName} objects are read as they are; SQL queries are not accepted.");
        var obj = Objects(context).FirstOrDefault(o => o.Equals(objectPath, StringComparison.OrdinalIgnoreCase))
                  ?? throw new ArgumentException($"'{objectPath}' is not in this connection's object list.");
        return await Engine.OpenReaderAsync(InnerFor(context, await SettingsAsync(context, obj, options.HasFilter ? options.FilterColumn : null, ct)), obj, options, ct);
    }

    protected static ConnectorDescriptor Describe(string key, string name, string summary, IEnumerable<ConnectorField> fields, string defaultObjects, string objectsHelp, bool writable = false) =>
        new(key, name, Category, writable ? ConnectionRole.Both : ConnectionRole.Source,
            ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.IncrementalRead
            | (writable ? ConnectorCapabilities.Write | ConnectorCapabilities.Upsert : 0),
            [.. fields,
             new("objects", "Objects to load (comma-separated)", FieldKind.Text, Default: defaultObjects, Help: objectsHelp),
             new("rateLimit", "Max requests per second", FieldKind.Number, Placeholder: "unlimited", Help: "Keeps within the application's API limits.")],
            [], summary);

    protected static Dictionary<string, string> Base(ConnectorContext c, string baseUrl, string obj, string path) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["baseUrl"] = baseUrl, ["endpoints"] = obj + "=" + path, ["format"] = RestConnector.Json, ["flattenDepth"] = "2",
        ["rateLimit"] = c.Get("rateLimit"), ["maxRetries"] = "5",
    };

    /// <summary>Reads one JSON document with the engine's client (authentication, host checks, retries).</summary>
    protected static async Task<JsonElement> GetAsync(ConnectorContext inner, string path, CancellationToken ct)
    {
        var baseUri = new Uri(inner.Get("baseUrl").TrimEnd('/') + "/");
        using var http = await RestConnector.CreateClientAsync(inner, baseUri, ct);
        return (await RestConnector.GetJsonAsync(http, path, inner, ct)).Clone();
    }

    protected static string Esc(string s) => Uri.EscapeDataString(s);
}

/// <summary>Salesforce: any object through SOQL (all queryable fields), OAuth 2.0 client credentials of a connected app.</summary>
public sealed partial class SalesforceConnector : SaasConnector
{
    public const string Key = "salesforce";
    protected override string[] DefaultObjects => ["Account", "Contact", "Opportunity", "Lead", "Case", "User"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Salesforce",
        "Salesforce objects through the REST API (SOQL): every queryable field, incremental on SystemModstamp or another date field.",
        [
            new("instanceUrl", "My Domain URL", FieldKind.Url, Required: true, Placeholder: "https://yourcompany.my.salesforce.com"),
            new("clientId", "Connected app consumer key", FieldKind.Text, Required: true, Help: "A connected app with the client credentials flow enabled and a run-as user."),
            new("secret", "Consumer secret", FieldKind.Secret),
            new("apiVersion", "API version", FieldKind.Text, Default: "61.0"),
            new("pageSize", "Records per page", FieldKind.Number, Default: "2000", Help: "200 to 2000."),
            new("maxFailures", "Records allowed to fail when writing", FieldKind.Number, Default: "0", Help: "As a destination: a load with more rejected records than this fails (records already accepted stay)."),
        ], "Account, Contact, Opportunity, Lead, Case, User", "Object API names, custom objects included (Invoice__c).", writable: true);

    static string Version(ConnectorContext c) => Regex.IsMatch(c.Get("apiVersion", "61.0"), @"^\d{2,3}\.0$") ? c.Get("apiVersion", "61.0") : throw new ArgumentException("API version looks like 61.0.");

    internal Dictionary<string, string> Common(ConnectorContext c, string obj, string path)
    {
        var inst = Https(c, "instanceUrl", "My Domain URL", "https://yourcompany.my.salesforce.com");
        var d = Base(c, inst + "/", obj, path);
        d["auth"] = RestConnector.OAuthClient; d["tokenUrl"] = inst + "/services/oauth2/token"; d["clientId"] = c.Get("clientId");
        d["recordsPath"] = "records"; d["paging"] = RestConnector.NextLink; d["nextPath"] = "nextRecordsUrl";
        d["headers"] = $"Sforce-Query-Options: batchSize={Math.Clamp(c.GetInt("pageSize") ?? 2000, 200, 2000)}";
        d["sinceFormat"] = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        return d;
    }

    /// <summary>The SOQL for one object; pure so it is tested.</summary>
    public static string Soql(string obj, IEnumerable<string> fields, string filterColumn) =>
        $"SELECT {string.Join(", ", fields)} FROM {obj}" + (filterColumn.Length > 0 ? $"[[ WHERE {filterColumn} > {{since}}]] ORDER BY {filterColumn}" : "");

    /// <summary>Compound and binary fields cannot be listed in a multi-row SOQL query; their parts are separate fields.</summary>
    public static IEnumerable<string> QueryableFields(JsonElement describe) =>
        describe.GetProperty("fields").EnumerateArray()
            .Where(f => f.GetProperty("type").GetString() is not ("address" or "location" or "base64"))
            .Select(f => f.GetProperty("name").GetString()!);

    protected override async Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var v = Version(c);
        var probe = Common(c, obj, $"services/data/v{v}/sobjects/{obj}/describe");
        var fields = QueryableFields(await GetAsync(Inner(c, probe), $"services/data/v{v}/sobjects/{obj}/describe", ct)).ToList();
        var soql = Soql(obj, fields, Column(filterColumn));
        // Escape everything but the template markers, so {since} is substituted (and escaped) at read time.
        var path = $"services/data/v{v}/query?q=" + Regex.Replace(soql, @"\[\[|\]\]|\{since\}|[^\[\]{]+|.", m => m.Value is "[[" or "]]" or "{since}" ? m.Value : Esc(m.Value));
        return Common(c, obj, path);
    }
}

/// <summary>HubSpot CRM objects with a private app token; every property of the object is requested.</summary>
public sealed partial class HubSpotConnector : SaasConnector
{
    public const string Key = "hubspot";
    public const int MaxPropertyChars = 6000;
    protected override string[] DefaultObjects => ["contacts", "companies", "deals", "tickets"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "HubSpot",
        "HubSpot CRM objects (contacts, companies, deals, tickets, custom objects) with all their properties, through a private app token.",
        [
            new("secret", "Private app access token", FieldKind.Secret, Help: "HubSpot › Settings › Integrations › Private apps, with the CRM read scopes."),
            new("properties", "Properties (blank = all)", FieldKind.Text, Placeholder: "email, firstname, lastname, lifecyclestage"),
            new("maxFailures", "Records allowed to fail when writing", FieldKind.Number, Default: "0", Help: "As a destination: a load with more rejected records than this fails (records already accepted stay)."),
        ], "contacts, companies, deals, tickets", "CRM object names, or custom object IDs such as p_invoices.", writable: true);

    /// <summary>Property names that fit in the request address (HubSpot reads them from the query string).</summary>
    public static List<string> Fit(IEnumerable<string> names)
    {
        var picked = new List<string>();
        var used = 0;
        foreach (var n in names)
        {
            if (used + n.Length + 1 > MaxPropertyChars) break;
            picked.Add(n); used += n.Length + 1;
        }
        return picked;
    }

    protected override async Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        Dictionary<string, string> D(string path)
        {
            var d = Base(c, ApiBase(c, "https://api.hubapi.com/"), obj, path);
            d["auth"] = RestConnector.Bearer; d["recordsPath"] = "results"; d["paging"] = RestConnector.Cursor;
            d["pageParam"] = "after"; d["sizeParam"] = "limit"; d["pageSize"] = "100"; d["nextPath"] = "paging.next.after";
            return d;
        }
        var wanted = c.Get("properties").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (wanted.Count == 0)
        {
            var props = await GetAsync(Inner(c, D("")), $"crm/v3/properties/{obj}", ct);
            wanted = props.GetProperty("results").EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToList();
        }
        var fit = Fit(wanted);
        return D($"crm/v3/objects/{obj}?archived=false" + (fit.Count > 0 ? "&properties=" + string.Join(",", fit.Select(Esc)) : ""));
    }
}

/// <summary>Dynamics 365 and Dataverse tables through the Web API (OData), with an Entra ID app registration.</summary>
public sealed class DynamicsConnector : SaasConnector
{
    public const string Key = "dynamics365";
    protected override string[] DefaultObjects => ["accounts", "contacts", "leads", "opportunities", "incidents"];
    protected override ISourceConnector Engine => ODataEngine;
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Dynamics 365 / Dataverse",
        "Dynamics 365 (Sales, Service, Finance through Dataverse) and Power Apps tables through the Dataverse Web API.",
        [
            new("environmentUrl", "Environment URL", FieldKind.Url, Required: true, Placeholder: "https://yourorg.crm4.dynamics.com"),
            new("tenantId", "Entra ID tenant (directory) ID", FieldKind.Text, Required: true),
            new("clientId", "Application (client) ID", FieldKind.Text, Required: true, Help: "An app registration added to the environment as an application user."),
            new("secret", "Client secret", FieldKind.Secret),
        ], "accounts, contacts, leads, opportunities, incidents", "Entity set names (plural, as in the Web API).");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var env = Https(c, "environmentUrl", "environment URL", "https://yourorg.crm4.dynamics.com");
        var tenant = c.Get("tenantId");
        if (!Regex.IsMatch(tenant, "^[A-Za-z0-9.-]{3,100}$")) throw new ArgumentException("Enter the Entra ID tenant ID (a GUID) or domain.");
        return Task.FromResult(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["baseUrl"] = env + "/api/data/v9.2/", ["auth"] = RestConnector.OAuthClient, ["clientId"] = c.Get("clientId"),
            ["tokenUrl"] = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token", ["scope"] = env + "/.default",
            ["pageSize"] = "5000", ["rateLimit"] = c.Get("rateLimit"),
        });
    }

    public override async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var inner = Inner(context, await SettingsAsync(context, Objects(context)[0], null, ct));
        var sets = (await ODataEngine.DiscoverAsync(inner, ct)).Objects.Select(o => o.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Objects(context).Where(o => !sets.Contains(o)).ToList();
        return new(true, $"Connected; the environment lists {sets.Count} tables." + (missing.Count > 0 ? $" Not found: {string.Join(", ", missing)}." : ""));
    }
}

/// <summary>Shopify Admin REST API with a custom app's access token.</summary>
public sealed class ShopifyConnector : SaasConnector
{
    public const string Key = "shopify";
    protected override string[] DefaultObjects => ["orders", "customers", "products"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Shopify",
        "Shopify store data (orders, customers, products and more) through the Admin API; incremental on updated_at.",
        [
            new("shop", "Store address", FieldKind.Text, Required: true, Placeholder: "yourstore.myshopify.com"),
            new("secret", "Admin API access token", FieldKind.Secret, Help: "From a custom app with read scopes for the objects you load."),
            new("apiVersion", "API version", FieldKind.Text, Default: "2024-10"),
        ], "orders, customers, products", "Admin API resources, such as orders, customers, products, inventory_items.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var shop = Https(c, "shop", "store address", "yourstore.myshopify.com");
        var v = c.Get("apiVersion", "2024-10");
        if (!Regex.IsMatch(v, @"^\d{4}-\d{2}$")) throw new ArgumentException("API version looks like 2024-10.");
        var d = Base(c, shop + "/", obj, $"admin/api/{v}/{obj}.json" + (obj == "orders" ? "?status=any" : ""));
        d["auth"] = RestConnector.ApiKey; d["headerName"] = "X-Shopify-Access-Token"; d["recordsPath"] = obj;
        d["paging"] = RestConnector.LinkHeader; d["sizeParam"] = "limit"; d["pageSize"] = "250";
        d["sinceParam"] = "updated_at_min"; d["sinceFormat"] = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        return Task.FromResult(d);
    }
}

/// <summary>Zendesk Support through the incremental export API (cursor based), with an API token.</summary>
public sealed class ZendeskConnector : SaasConnector
{
    public const string Key = "zendesk";
    protected override string[] DefaultObjects => ["tickets", "users", "organizations"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Zendesk",
        "Zendesk Support tickets, users and organizations through the incremental export API; changes since the last run.",
        [
            new("subdomain", "Zendesk address", FieldKind.Text, Required: true, Placeholder: "yourcompany.zendesk.com"),
            new("email", "Agent e-mail", FieldKind.Text, Required: true),
            new("secret", "API token", FieldKind.Secret, Help: "Admin Center › Apps and integrations › Zendesk API."),
        ], "tickets, users, organizations", "tickets, users or organizations (the objects with an incremental export).");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        if (obj is not ("tickets" or "users" or "organizations")) throw new ArgumentException($"Zendesk exports tickets, users and organizations; '{obj}' is not one of them.");
        var host = Https(c, "subdomain", "Zendesk address", "yourcompany.zendesk.com");
        var d = Base(c, host + "/", obj, $"api/v2/incremental/{obj}/cursor.json?start_time=[[{{since}}||0]]");
        d["auth"] = RestConnector.Basic; d["username"] = c.Get("email") + "/token"; d["recordsPath"] = obj;
        d["paging"] = RestConnector.NextLink; d["nextPath"] = "after_url"; d["hasMorePath"] = "";
        d["sinceFormat"] = "unix";
        return Task.FromResult(d);
    }
}

/// <summary>Jira Cloud: issues by JQL (all fields), projects and users, with an e-mail and API token.</summary>
public sealed class JiraConnector : SaasConnector
{
    public const string Key = "jira";
    protected override string[] DefaultObjects => ["issues", "projects", "users"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Jira Cloud",
        "Jira Cloud issues (by JQL, all fields), projects and users; issues load incrementally on their updated time.",
        [
            new("site", "Site address", FieldKind.Text, Required: true, Placeholder: "yourcompany.atlassian.net"),
            new("email", "Account e-mail", FieldKind.Text, Required: true),
            new("secret", "API token", FieldKind.Secret, Help: "id.atlassian.com › Security › API tokens."),
            new("jql", "Issues to load (JQL)", FieldKind.Text, Default: "updated >= -3650d", Help: "Jira needs a bounded query: a project or a date range."),
        ], "issues, projects, users", "issues, projects and users.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var site = Https(c, "site", "site address", "yourcompany.atlassian.net");
        var jql = c.Get("jql", "updated >= -3650d");
        var (path, records, paging) = obj switch
        {
            "issues" => ($"rest/api/3/search/jql?fields=*all&jql=" + Esc($"({jql})") + "[[" + Esc(" AND updated >= \"") + "{since}" + Esc("\"") + "]]" + Esc(" ORDER BY updated ASC"), "issues", RestConnector.Cursor),
            "projects" => ("rest/api/3/project/search", "values", RestConnector.OffsetLimit),
            "users" => ("rest/api/3/users/search", "", RestConnector.OffsetLimit),
            _ => throw new ArgumentException($"Jira objects are issues, projects and users; '{obj}' is not one of them."),
        };
        var d = Base(c, site + "/", obj, path);
        d["auth"] = RestConnector.Basic; d["username"] = c.Get("email"); d["recordsPath"] = records; d["paging"] = paging;
        if (paging == RestConnector.Cursor) { d["pageParam"] = "nextPageToken"; d["nextPath"] = "nextPageToken"; d["sizeParam"] = "maxResults"; d["pageSize"] = "100"; }
        else { d["pageParam"] = "startAt"; d["sizeParam"] = "maxResults"; d["pageSize"] = "100"; }
        d["sinceFormat"] = "yyyy-MM-dd HH:mm";
        return Task.FromResult(d);
    }
}

/// <summary>ServiceNow tables through the Table API, with a user and password (basic authentication).</summary>
public sealed class ServiceNowConnector : SaasConnector
{
    public const string Key = "servicenow";
    protected override string[] DefaultObjects => ["incident", "problem", "change_request", "sys_user", "cmdb_ci"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "ServiceNow",
        "ServiceNow tables (incidents, problems, changes, users, CMDB) through the Table API; incremental on sys_updated_on.",
        [
            new("instanceUrl", "Instance URL", FieldKind.Url, Required: true, Placeholder: "https://yourcompany.service-now.com"),
            new("username", "User", FieldKind.Text, Required: true, Help: "An integration user with read roles on the tables."),
            new("secret", "Password", FieldKind.Secret),
        ], "incident, problem, change_request, sys_user, cmdb_ci", "Table names, as in the Table API.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var inst = Https(c, "instanceUrl", "instance URL", "https://yourcompany.service-now.com");
        var col = Column(filterColumn) is { Length: > 0 } f ? f : "sys_updated_on";
        var d = Base(c, inst + "/", obj, $"api/now/table/{obj}?sysparm_exclude_reference_link=true&sysparm_display_value=false" +
            $"&sysparm_query=[[{Esc(col + ">")}{{since}}{Esc("^")}]]ORDERBY{Esc(col)}");
        d["auth"] = RestConnector.Basic; d["username"] = c.Get("username"); d["recordsPath"] = "result";
        d["paging"] = RestConnector.OffsetLimit; d["pageParam"] = "sysparm_offset"; d["sizeParam"] = "sysparm_limit"; d["pageSize"] = "1000";
        d["sinceFormat"] = "yyyy-MM-dd HH:mm:ss";
        return Task.FromResult(d);
    }
}

/// <summary>Stripe objects with a restricted (read-only) API key.</summary>
public sealed class StripeConnector : SaasConnector
{
    public const string Key = "stripe";
    protected override string[] DefaultObjects => ["customers", "charges", "invoices", "subscriptions", "payment_intents", "products"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Stripe",
        "Stripe customers, charges, invoices, subscriptions and more; incremental loads pick up newly created objects.",
        [new("secret", "Restricted API key (read only)", FieldKind.Secret, Help: "Developers › API keys › Create restricted key, with read access.")],
        "customers, charges, invoices, subscriptions, payment_intents, products", "List API names, such as customers, invoices, refunds, balance_transactions.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var d = Base(c, ApiBase(c, "https://api.stripe.com/v1/"), obj, obj);
        d["auth"] = RestConnector.Bearer; d["recordsPath"] = "data"; d["paging"] = RestConnector.Cursor;
        d["pageParam"] = "starting_after"; d["nextPath"] = "$last.id"; d["sizeParam"] = "limit"; d["pageSize"] = "100"; d["hasMorePath"] = "has_more";
        d["sinceParam"] = "created[gt]"; d["sinceFormat"] = "unix";
        return Task.FromResult(d);
    }
}
