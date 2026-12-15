using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>
/// Odoo (Community or Enterprise, on-premises or Odoo.sh/Online) through its external JSON-RPC API with an API key.
/// Each model is an object; records are read with search_read in id order, and incremental loads filter on write_date.
/// </summary>
public sealed class OdooConnector : SaasConnector
{
    public const string Key = "odoo";
    protected override string[] DefaultObjects => ["res_partner", "sale_order", "account_move", "product_product", "stock_move"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Odoo",
        "Odoo models (contacts, sales, invoices, products, stock…) through the external API with an API key; incremental on write_date.",
        [
            new("url", "Odoo address", FieldKind.Url, Required: true, Placeholder: "https://yourcompany.odoo.com"),
            new("database", "Database", FieldKind.Text, Required: true),
            new("username", "User (login e-mail)", FieldKind.Text, Required: true),
            new("secret", "API key", FieldKind.Secret, Help: "Odoo › Preferences › Account security › New API key."),
        ], "res_partner, sale_order, account_move, product_product, stock_move",
        "Model names with underscores instead of dots (res.partner → res_partner).");

    /// <summary>Object names use underscores (letters only in the object list); Odoo's models use dots.</summary>
    public static string Model(string obj) => obj.Replace('_', '.');

    static string J(object? v) => JsonSerializer.Serialize(v);

    /// <summary>The search_read call for one page; {offset}, {size} and [[…{since}…]] are filled by the engine. Pure, so it is tested.</summary>
    public static string Body(string db, long uid, string apiKey, string model, string filterColumn) =>
        "{\"jsonrpc\": \"2.0\", \"method\": \"call\", \"id\": 1, \"params\": {\"service\": \"object\", \"method\": \"execute_kw\", \"args\": [" +
        $"{J(db)}, {uid}, {J(apiKey)}, {J(model)}, \"search_read\", " +
        // Spaced brackets: "[[ … || … ]]" is the engine's conditional, so the JSON never writes two brackets together.
        (filterColumn.Length > 0 ? $"[ [ [[ [ {J(filterColumn)}, \">\", \"{{since}}\" ]||]] ] ]" : "[ [ ] ]") +
        $", {{\"fields\": [], \"offset\": {{offset}}, \"limit\": {{size}}, \"order\": {J(filterColumn.Length > 0 ? filterColumn + " asc, id asc" : "id asc")}}}]}}}}";

    async Task<long> UidAsync(ConnectorContext c, string root, CancellationToken ct)
    {
        using var http = new HttpClient(RestConnector.SharedHandler(c, new Uri(root)), disposeHandler: false) { BaseAddress = new Uri(root), Timeout = c.Timeout };
        var call = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["method"] = "call", ["id"] = 1,
            ["params"] = new JsonObject { ["service"] = "common", ["method"] = "authenticate", ["args"] = new JsonArray(c.Get("database"), c.Get("username"), c.Secret ?? "", new JsonObject()) },
        };
        var (status, body) = await ApiTableWriter.SendJsonAsync(http, HttpMethod.Post, "jsonrpc", call, ct);
        if (status != 200) throw new InvalidOperationException($"Odoo answered {status}.");
        if (body.TryGetProperty("error", out var err)) throw new InvalidOperationException("Odoo refused the sign-in: " + (err.TryGetProperty("data", out var d) && d.TryGetProperty("message", out var m) ? m.GetString() : err.ToString()));
        return body.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt64()
            : throw new InvalidOperationException("Odoo did not accept the user and API key for that database.");
    }

    protected override async Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var root = Https(c, "url", "Odoo address", "https://yourcompany.odoo.com") + "/";
        if (c.Get("database").Length == 0) throw new ArgumentException("Enter the Odoo database name.");
        var uid = await UidAsync(c, root, ct);
        var col = Column(filterColumn) is { Length: > 0 } f ? f : "write_date";
        var d = Base(c, root, obj, "jsonrpc");
        d["method"] = "POST"; d["body"] = Body(c.Get("database"), uid, c.Secret ?? "", Model(obj), col);
        d["recordsPath"] = "result"; d["paging"] = RestConnector.OffsetLimit; d["pageSize"] = "1000";
        d["sinceFormat"] = "yyyy-MM-dd HH:mm:ss";
        return d;
    }
}

/// <summary>Microsoft Dynamics 365 Business Central through its API v2.0 (OData), with an Entra ID app registration.</summary>
public sealed class BusinessCentralConnector : SaasConnector
{
    public const string Key = "businesscentral";
    protected override string[] DefaultObjects => ["customers", "vendors", "items", "salesInvoices", "purchaseInvoices", "generalLedgerEntries"];
    protected override ISourceConnector Engine => ODataEngine;
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Dynamics 365 Business Central",
        "Business Central (online) API v2.0: customers, vendors, items, invoices, ledger entries…; incremental on lastModifiedDateTime.",
        [
            new("tenantId", "Entra ID tenant ID", FieldKind.Text, Required: true),
            new("environment", "Environment", FieldKind.Text, Default: "Production"),
            new("company", "Company (name or ID)", FieldKind.Text, Required: true),
            new("clientId", "Application (client) ID", FieldKind.Text, Required: true, Help: "Registered in Business Central's Microsoft Entra Applications page with read permissions."),
            new("secret", "Client secret", FieldKind.Secret),
        ], "customers, vendors, items, salesInvoices, purchaseInvoices, generalLedgerEntries", "API v2.0 entity sets.");

    string ApiRoot(ConnectorContext c)
    {
        var tenant = c.Get("tenantId");
        if (!Regex.IsMatch(tenant, "^[A-Za-z0-9.-]{3,100}$")) throw new ArgumentException("Enter the Entra ID tenant ID.");
        var env = c.Get("environment", "Production");
        if (!Regex.IsMatch(env, "^[A-Za-z0-9_-]{1,50}$")) throw new ArgumentException("The environment name has letters, digits, - and _ only.");
        return ApiBase(c, "https://api.businesscentral.dynamics.com/").TrimEnd('/') + $"/v2.0/{tenant}/{env}/api/v2.0/";
    }

    Dictionary<string, string> Auth(ConnectorContext c, string baseUrl) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["baseUrl"] = baseUrl, ["auth"] = RestConnector.OAuthClient, ["clientId"] = c.Get("clientId"),
        ["tokenUrl"] = c.Get("tokenUrlOverride").Length > 0 ? c.Get("tokenUrlOverride") : $"https://login.microsoftonline.com/{c.Get("tenantId")}/oauth2/v2.0/token",
        ["scope"] = "https://api.businesscentral.dynamics.com/.default", ["pageSize"] = "5000", ["rateLimit"] = c.Get("rateLimit"),
    };

    /// <summary>The company's ID: given directly, or looked up by name.</summary>
    async Task<string> CompanyAsync(ConnectorContext c, CancellationToken ct)
    {
        var company = c.Get("company");
        if (Guid.TryParse(company, out var g)) return g.ToString();
        var root = ApiRoot(c);
        var list = await GetAsync(Inner(c, Auth(c, root)), "companies?$select=id,name", ct);
        var match = list.GetProperty("value").EnumerateArray().FirstOrDefault(x => string.Equals(x.GetProperty("name").GetString(), company, StringComparison.OrdinalIgnoreCase));
        return match.ValueKind == JsonValueKind.Object ? match.GetProperty("id").GetString()!
            : throw new ArgumentException($"Business Central has no company named '{company}' in this environment.");
    }

    protected override async Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct) =>
        Auth(c, ApiRoot(c) + $"companies({await CompanyAsync(c, ct)})/");
}

/// <summary>
/// Oracle Fusion Cloud Applications (ERP and SCM, HCM, Sales and Service) through their REST APIs, with basic or OAuth sign-in.
/// Resources are read with offset paging; incremental loads filter on LastUpdateDate (or the pipeline's watermark field).
/// </summary>
public sealed class OracleFusionConnector : SaasConnector
{
    public const string Key = "oraclefusion";
    public const string Erp = "ERP and SCM (fscmRestApi)", Hcm = "HCM (hcmRestApi)", Cx = "Sales and Service (crmRestApi)";
    protected override string[] DefaultObjects => ["invoices", "suppliers", "purchaseOrders", "receivablesInvoices"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Oracle Fusion Cloud",
        "Oracle Fusion Cloud ERP, SCM, HCM and Sales REST resources (offset paging); incremental on LastUpdateDate.",
        [
            new("host", "Fusion address", FieldKind.Url, Required: true, Placeholder: "https://xxxx.fa.em2.oraclecloud.com"),
            new("api", "Application", FieldKind.Choice, Default: Erp, Choices: [Erp, Hcm, Cx]),
            new("version", "REST version", FieldKind.Text, Default: "latest", Help: "latest, or a release such as 11.13.18.05."),
            new("auth", "Sign-in", FieldKind.Choice, Default: RestConnector.Basic, Choices: [RestConnector.Basic, RestConnector.OAuthClient]),
            new("username", "User", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.Basic, Help: "An integration user with the read roles for these resources."),
            new("tokenUrl", "OAuth token URL (IAM)", FieldKind.Url, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("clientId", "OAuth client ID", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("scope", "OAuth scope", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("secret", "Password or client secret", FieldKind.Secret),
        ], "invoices, suppliers, purchaseOrders, receivablesInvoices", "REST resource names, such as invoices, suppliers, workers, accounts.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var host = Https(c, "host", "Fusion address", "https://xxxx.fa.em2.oraclecloud.com");
        var api = c.Get("api", Erp) switch { Hcm => "hcmRestApi", Cx => "crmRestApi", _ => "fscmRestApi" };
        var version = c.Get("version", "latest");
        if (!Regex.IsMatch(version, @"^(latest|\d+(\.\d+){1,4})$")) throw new ArgumentException("The REST version is latest or a release number such as 11.13.18.05.");
        var col = Column(filterColumn) is { Length: > 0 } f ? f : "LastUpdateDate";
        var d = Base(c, host + "/", obj, $"{api}/resources/{version}/{obj}?onlyData=true&totalResults=false" +
            $"[[&q={Esc(col)}%3E%27{{since}}%27&orderBy={Esc(col)}%3Aasc]]");
        d["auth"] = c.Get("auth", RestConnector.Basic); d["username"] = c.Get("username");
        d["tokenUrl"] = c.Get("tokenUrl"); d["clientId"] = c.Get("clientId"); d["scope"] = c.Get("scope");
        d["headers"] = "REST-Framework-Version: 4";
        d["recordsPath"] = "items"; d["paging"] = RestConnector.OffsetLimit; d["pageParam"] = "offset"; d["sizeParam"] = "limit"; d["pageSize"] = "500";
        d["hasMorePath"] = "hasMore"; d["sinceFormat"] = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        return Task.FromResult(d);
    }
}

/// <summary>Zoho CRM modules (any data centre, including Saudi Arabia) with a self-client refresh token.</summary>
public sealed class ZohoCrmConnector : SaasConnector
{
    public const string Key = "zohocrm";
    public const int MaxFields = 50;
    protected override string[] DefaultObjects => ["Leads", "Contacts", "Accounts", "Deals"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Zoho CRM",
        "Zoho CRM modules (leads, contacts, accounts, deals, custom modules) with up to 50 fields each, through a refresh token.",
        [
            new("dataCentre", "Data centre", FieldKind.Choice, Default: "com", Choices: ["com", "eu", "in", "com.au", "jp", "sa", "ca", "com.cn"],
                Help: "The ending of your Zoho address: zoho.com, zoho.eu, zoho.sa…"),
            new("clientId", "Client ID (self client)", FieldKind.Text, Required: true),
            new("secret", "Credentials (JSON)", FieldKind.Secret, Help: "{\"client_secret\": \"…\", \"refresh_token\": \"…\"} from Zoho's API console (self client, scope ZohoCRM.modules.READ and ZohoCRM.settings.fields.READ)."),
            new("fields", "Fields (blank = the first 50 of each module)", FieldKind.Text, Placeholder: "Last_Name, Email, Company, Modified_Time"),
        ], "Leads, Contacts, Accounts, Deals", "Module API names, as in Zoho's developer space.");

    (string ClientSecret, string RefreshToken) Secrets(ConnectorContext c)
    {
        try
        {
            var j = JsonDocument.Parse(c.Secret ?? "").RootElement;
            return (j.GetProperty("client_secret").GetString()!, j.GetProperty("refresh_token").GetString()!);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new ArgumentException("Paste the credentials as JSON: client_secret and refresh_token."); }
    }

    protected override async Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var dc = c.Get("dataCentre", "com");
        if (!Regex.IsMatch(dc, @"^[a-z]{2,3}(\.[a-z]{2})?$")) throw new ArgumentException("Choose the Zoho data centre.");
        var (clientSecret, refresh) = Secrets(c);
        var d = Base(c, ApiBase(c, $"https://www.zohoapis.{dc}/"), obj, "");
        d["auth"] = RestConnector.RefreshToken; d["clientId"] = c.Get("clientId"); d["refreshToken"] = refresh;
        d["tokenUrl"] = c.Get("tokenUrlOverride").Length > 0 ? c.Get("tokenUrlOverride") : $"https://accounts.zoho.{dc}/oauth/v2/token";
        d["__clientSecret"] = clientSecret;
        var fields = c.Get("fields").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (fields.Count == 0)
        {
            var settings = await GetAsync(InnerFor(c, new Dictionary<string, string>(d)), $"crm/v7/settings/fields?module={Esc(obj)}", ct);
            fields = settings.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("api_name").GetString()!).ToList();
        }
        // Zoho returns at most 50 fields per request; the record ID always comes.
        d["endpoints"] = $"{obj}=crm/v7/{obj}?fields={string.Join(",", fields.Take(MaxFields).Select(Esc))}";
        d["recordsPath"] = "data"; d["paging"] = RestConnector.Cursor; d["pageParam"] = "page_token"; d["nextPath"] = "info.next_page_token";
        d["sizeParam"] = "per_page"; d["pageSize"] = "200";
        return d;
    }

    protected override ConnectorContext InnerFor(ConnectorContext c, Dictionary<string, string> settings)
    {
        var secret = settings.TryGetValue("__clientSecret", out var s) ? s : c.Secret;
        var copy = new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase);
        copy.Remove("__clientSecret");
        return new(copy, secret, c.Timeout);
    }
}
