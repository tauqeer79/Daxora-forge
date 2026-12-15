using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>Freshdesk tickets, contacts and companies with an API key.</summary>
public sealed class FreshdeskConnector : SaasConnector
{
    public const string Key = "freshdesk";
    protected override string[] DefaultObjects => ["tickets", "contacts", "companies", "agents", "groups"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Freshdesk",
        "Freshdesk tickets, contacts, companies, agents and groups; tickets and contacts load incrementally on updated_at.",
        [
            new("domain", "Freshdesk address", FieldKind.Text, Required: true, Placeholder: "yourcompany.freshdesk.com"),
            new("secret", "API key", FieldKind.Secret, Help: "Profile settings › Your API key."),
        ], "tickets, contacts, companies, agents, groups", "tickets, contacts, companies, agents or groups.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var host = Https(c, "domain", "Freshdesk address", "yourcompany.freshdesk.com");
        var path = obj switch
        {
            // Without a date Freshdesk lists only the last 30 days of tickets, so a full load starts from 2015.
            "tickets" => "api/v2/tickets?order_by=updated_at&order_type=asc&updated_since=[[{since}||2015-01-01T00%3A00%3A00Z]]",
            "contacts" => "api/v2/contacts?[[_updated_since={since}]]",
            "companies" or "agents" or "groups" => $"api/v2/{obj}",
            _ => throw new ArgumentException($"Freshdesk objects are tickets, contacts, companies, agents and groups; '{obj}' is not one of them."),
        };
        var d = Base(c, host + "/", obj, path);
        // Freshdesk's basic authentication is the API key as the user and any password.
        d["auth"] = RestConnector.Basic; d["username"] = c.Secret ?? "";
        d["paging"] = RestConnector.LinkHeader; d["sizeParam"] = "per_page"; d["pageSize"] = "100";
        d["sinceFormat"] = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        return Task.FromResult(d);
    }
}

/// <summary>Xero accounting through a custom connection (OAuth 2.0 client credentials, one organisation).</summary>
public sealed class XeroConnector : SaasConnector
{
    public const string Key = "xero";
    protected override string[] DefaultObjects => ["Invoices", "Contacts", "Accounts", "Payments", "CreditNotes", "BankTransactions", "Items"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Xero",
        "Xero accounting (invoices, contacts, accounts, payments, bank transactions…) through a custom connection; incremental on UpdatedDateUTC.",
        [
            new("clientId", "Custom connection client ID", FieldKind.Text, Required: true, Help: "Xero developer portal › Custom connection, authorised for your organisation."),
            new("secret", "Client secret", FieldKind.Secret),
            new("scope", "Scopes", FieldKind.Text, Default: "accounting.transactions.read accounting.contacts.read accounting.settings.read",
                Help: "As granted to the custom connection (Xero's newer granular scopes go here too)."),
        ], "Invoices, Contacts, Accounts, Payments, CreditNotes, BankTransactions, Items", "Accounting API endpoints, as Xero names them.");

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var d = Base(c, ApiBase(c, "https://api.xero.com/api.xro/2.0/"), obj, $"{obj}?[[where=UpdatedDateUTC%3E%3DDateTime({{since}})]]");
        d["auth"] = RestConnector.OAuthClient; d["tokenAuth"] = "basic"; d["clientId"] = c.Get("clientId"); d["scope"] = c.Get("scope", "accounting.transactions.read accounting.contacts.read accounting.settings.read");
        d["tokenUrl"] = c.Get("tokenUrlOverride").Length > 0 ? Https(c, "tokenUrlOverride", "token address") + "/connect/token" : "https://identity.xero.com/connect/token";
        d["headers"] = "Accept: application/json";
        d["recordsPath"] = obj; d["paging"] = RestConnector.PageNumber; d["pageParam"] = "page"; d["sizeParam"] = "pageSize"; d["pageSize"] = "1000";
        d["sinceFormat"] = "yyyy,MM,dd,HH,mm,ss";
        return Task.FromResult(d);
    }
}

/// <summary>
/// SAP S/4HANA, SAP Gateway and SAP BTP OData services. OData V2 services (most of SAP's published APIs, such as
/// API_BUSINESS_PARTNER) are read with server paging and $filter on a change date; V4 services go to the OData engine.
/// </summary>
public sealed class SapConnector : SaasConnector
{
    public const string Key = "sap";
    public const string V2 = "OData V2", V4 = "OData V4";
    protected override string[] DefaultObjects => ["A_BusinessPartner"];
    protected override ISourceConnector Engine => throw new InvalidOperationException();   // chosen per version below
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "SAP (S/4HANA, Gateway OData)",
        "SAP S/4HANA and SAP Gateway OData services (V2 and V4), Basic or OAuth (BTP) sign-in; incremental on a change-date field.",
        [
            new("serviceUrl", "Service root URL", FieldKind.Url, Required: true, Placeholder: "https://s4.corp.local/sap/opu/odata/sap/API_BUSINESS_PARTNER"),
            new("version", "OData version", FieldKind.Choice, Default: V2, Choices: [V2, V4]),
            new("sapClient", "SAP client (sap-client)", FieldKind.Text, Placeholder: "100"),
            new("auth", "Sign-in", FieldKind.Choice, Default: RestConnector.Basic, Choices: [RestConnector.Basic, RestConnector.OAuthClient]),
            new("username", "User", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.Basic),
            new("tokenUrl", "OAuth token URL", FieldKind.Url, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("clientId", "OAuth client ID", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("secret", "Password or client secret", FieldKind.Secret),
            new("dateLiteral", "Change-date field type (V2)", FieldKind.Choice, Default: "Edm.DateTimeOffset", Choices: ["Edm.DateTimeOffset", "Edm.DateTime"],
                Help: "How the incremental field is typed in the service's $metadata."),
        ], "A_BusinessPartner", "Entity sets of the service, such as A_BusinessPartner, A_SalesOrder.");

    Dictionary<string, string> Common(ConnectorContext c, string obj, string path)
    {
        var root = c.Get("serviceUrl").Trim().TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out var u) || !(u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback))
            throw new ArgumentException("The service root URL must be an https address.");
        var d = Base(c, root + "/", obj, path);
        d["auth"] = c.Get("auth", RestConnector.Basic); d["username"] = c.Get("username");
        d["tokenUrl"] = c.Get("tokenUrl"); d["clientId"] = c.Get("clientId");
        return d;
    }

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var client = c.Get("sapClient");
        if (client.Length > 0 && !Regex.IsMatch(client, @"^\d{3}$")) throw new ArgumentException("The SAP client is three digits, such as 100.");
        var cq = client.Length > 0 ? "&sap-client=" + client : "";
        if (c.Get("version", V2) == V4)
        {
            var d4 = Common(c, obj, obj);
            if (client.Length > 0) d4["headers"] = "sap-client: " + client;
            return Task.FromResult(d4);
        }
        var col = Column(filterColumn);
        var literal = c.Get("dateLiteral", "Edm.DateTimeOffset") == "Edm.DateTime" ? "datetime" : "datetimeoffset";
        var filter = col.Length > 0 ? $"[[&$filter={Esc(col)}%20gt%20{literal}'{{since}}'&$orderby={Esc(col)}]]" : "";
        var d = Common(c, obj, $"{obj}?$format=json{cq}{filter}");
        d["recordsPath"] = "d.results"; d["paging"] = RestConnector.NextLink; d["nextPath"] = "d.__next";
        d["sinceFormat"] = literal == "datetime" ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm:ss'Z'";
        d["flattenDepth"] = "1";
        return Task.FromResult(d);
    }

    public override async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var inner = Inner(context, await SettingsAsync(context, Objects(context)[0], null, ct));
        return context.Get("version", V2) == V4 ? await ODataEngine.TestAsync(inner, ct) : await RestEngine.TestAsync(inner, ct);
    }

    public override async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        var obj = Objects(context).FirstOrDefault(o => o.Equals(objectPath, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"'{objectPath}' is not in this connection's object list.");
        var inner = Inner(context, await SettingsAsync(context, obj, options.HasFilter ? options.FilterColumn : null, ct));
        return context.Get("version", V2) == V4 ? await ODataEngine.OpenReaderAsync(inner, obj, options, ct) : await RestEngine.OpenReaderAsync(inner, obj, options, ct);
    }
}

/// <summary>NetSuite records through SuiteQL (REST), signed with token-based authentication (OAuth 1.0, HMAC-SHA256).</summary>
public sealed class NetSuiteConnector : SaasConnector
{
    public const string Key = "netsuite";
    protected override string[] DefaultObjects => ["customer", "transaction", "item", "vendor", "employee"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "NetSuite",
        "NetSuite records through SuiteQL with token-based authentication; incremental on lastmodifieddate.",
        [
            new("account", "Account ID", FieldKind.Text, Required: true, Placeholder: "1234567 or 1234567_SB1"),
            new("consumerKey", "Consumer key (integration record)", FieldKind.Text, Required: true),
            new("tokenId", "Token ID", FieldKind.Text, Required: true),
            new("secret", "Consumer secret and token secret", FieldKind.Secret, Help: "Both, separated by a space: the consumer secret first, then the token secret."),
        ], "customer, transaction, item, vendor, employee", "SuiteQL record types, such as customer, transaction, transactionline, item.");

    static string Account(ConnectorContext c)
    {
        var a = c.Get("account").Trim();
        if (!Regex.IsMatch(a, @"^[A-Za-z0-9_-]{3,40}$")) throw new ArgumentException("Enter the NetSuite account ID, such as 1234567 or 1234567_SB1.");
        return a;
    }

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var account = Account(c);
        var host = ApiBase(c, $"https://{account.ToLowerInvariant().Replace('_', '-')}.suitetalk.api.netsuite.com/");
        var col = Column(filterColumn) is { Length: > 0 } f ? f : "lastmodifieddate";
        var d = Base(c, host, obj, "services/rest/query/v1/suiteql");
        d["method"] = "POST";
        d["body"] = $"{{\"q\": \"SELECT * FROM {obj}[[ WHERE {col} > TO_TIMESTAMP('{{since}}', 'YYYY-MM-DD HH24:MI:SS') ORDER BY {col}]]\"}}";
        d["headers"] = "Prefer: transient";
        d["recordsPath"] = "items"; d["paging"] = RestConnector.OffsetLimit; d["pageParam"] = "offset"; d["sizeParam"] = "limit"; d["pageSize"] = "1000";
        d["hasMorePath"] = "hasMore"; d["sinceFormat"] = "yyyy-MM-dd HH:mm:ss";
        var parts = (c.Secret ?? "").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) throw new ArgumentException("Enter the consumer secret and the token secret, separated by a space.");
        d["auth"] = RestConnector.OAuth1; d["consumerKey"] = c.Get("consumerKey"); d["tokenId"] = c.Get("tokenId"); d["tokenSecret"] = parts[1];
        d["realm"] = account.ToUpperInvariant().Replace('-', '_');
        d["__consumerSecret"] = parts[0];
        return Task.FromResult(d);
    }

    protected override ConnectorContext InnerFor(ConnectorContext c, Dictionary<string, string> settings)
    {
        var secret = settings["__consumerSecret"];
        settings.Remove("__consumerSecret");
        return new(settings, secret, c.Timeout);
    }
}

/// <summary>Google Ads reports by GAQL (one query per object), with a developer token and an OAuth refresh token.</summary>
public sealed class GoogleAdsConnector : SaasConnector
{
    public const string Key = "googleads";
    public const string DefaultQuery = "campaign_daily=SELECT segments.date, campaign.id, campaign.name, metrics.impressions, metrics.clicks, metrics.cost_micros, metrics.conversions FROM campaign WHERE segments.date [[BETWEEN '{since}' AND '{today}'||DURING LAST_30_DAYS]]";
    protected override string[] DefaultObjects => ["campaign_daily"];
    public override ConnectorDescriptor Descriptor { get; } = Describe(Key, "Google Ads",
        "Google Ads reports by GAQL query: each named query becomes an object; incremental on segments.date.",
        [
            new("customerId", "Customer ID", FieldKind.Text, Required: true, Placeholder: "123-456-7890"),
            new("loginCustomerId", "Manager (login) customer ID", FieldKind.Text, Placeholder: "when access is through a manager account"),
            new("clientId", "OAuth client ID", FieldKind.Text, Required: true),
            new("secret", "Credentials (JSON)", FieldKind.Secret, Help: "{\"developer_token\": \"…\", \"client_secret\": \"…\", \"refresh_token\": \"…\"} — the values from your google-ads.yaml."),
            new("queries", "Queries (name=GAQL, one per line)", FieldKind.Text, Default: DefaultQuery,
                Help: "Write [[BETWEEN '{since}' AND '{today}'||DURING LAST_30_DAYS]] where the date range goes, so later runs load only new days."),
            new("apiVersion", "API version", FieldKind.Text, Default: "v21", Help: "Google retires Ads API versions about a year after release; raise it when they do."),
        ], "campaign_daily", "Names from the queries above.");

    public static IReadOnlyDictionary<string, string> Queries(ConnectorContext c)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in c.Get("queries", DefaultQuery).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = line.IndexOf('=');
            if (i <= 0) throw new ArgumentException("Each query line is name=GAQL.");
            var name = line[..i].Trim();
            if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]{0,79}$")) throw new ArgumentException($"'{name}' is not a valid query name (letters, digits and underscores).");
            d[name] = line[(i + 1)..].Trim();
        }
        if (d.Count == 0) throw new ArgumentException("Add at least one query.");
        return d;
    }

    public override IReadOnlyList<string> Objects(ConnectorContext c) => Queries(c).Keys.ToList();

    protected override Task<Dictionary<string, string>> SettingsAsync(ConnectorContext c, string obj, string? filterColumn, CancellationToken ct)
    {
        var customer = c.Get("customerId").Replace("-", "");
        if (!Regex.IsMatch(customer, @"^\d{10}$")) throw new ArgumentException("The customer ID is ten digits, such as 123-456-7890.");
        var login = c.Get("loginCustomerId").Replace("-", "");
        if (login.Length > 0 && !Regex.IsMatch(login, @"^\d{10}$")) throw new ArgumentException("The manager customer ID is ten digits.");
        var version = c.Get("apiVersion", "v21");
        if (!Regex.IsMatch(version, @"^v\d{2}$")) throw new ArgumentException("The API version looks like v21.");
        JsonElement secret;
        try { secret = JsonDocument.Parse(c.Secret ?? "").RootElement.Clone(); }
        catch (JsonException) { throw new ArgumentException("Paste the credentials as JSON: developer_token, client_secret and refresh_token."); }
        string S(string k) => secret.TryGetProperty(k, out var v) && v.GetString() is { Length: > 0 } x ? x : throw new ArgumentException($"The credentials JSON has no {k}.");
        var query = Queries(c)[obj];
        var d = Base(c, ApiBase(c, "https://googleads.googleapis.com/"), obj, $"{version}/customers/{customer}/googleAds:search");
        d["method"] = "POST";
        d["body"] = "{\"query\": " + JsonSerializer.Serialize(query) + ", \"pageToken\": \"{cursor}\"}";
        d["headers"] = $"developer-token: {S("developer_token")}" + (login.Length > 0 ? $"; login-customer-id: {login}" : "");
        d["auth"] = RestConnector.RefreshToken; d["clientId"] = c.Get("clientId"); d["refreshToken"] = S("refresh_token");
        d["tokenUrl"] = c.Get("tokenUrlOverride").Length > 0 ? c.Get("tokenUrlOverride") : "https://oauth2.googleapis.com/token";
        d["recordsPath"] = "results"; d["paging"] = RestConnector.Cursor; d["nextPath"] = "nextPageToken";
        d["sinceFormat"] = "yyyy-MM-dd";
        d["__clientSecret"] = S("client_secret");
        return Task.FromResult(d);
    }

    protected override ConnectorContext InnerFor(ConnectorContext c, Dictionary<string, string> settings)
    {
        var secret = settings["__clientSecret"];
        settings.Remove("__clientSecret");
        return new(settings, secret, c.Timeout);
    }
}

/// <summary>
/// Google Analytics 4 reports through the Data API with a service account. Each object is a report: dimensions and metrics;
/// the date dimension becomes a date column and metrics become numbers. Incremental loads re-read from the last date.
/// </summary>
public sealed class GoogleAnalyticsConnector : IConnector, ISourceConnector
{
    public const string Key = "ga4";
    public const string DefaultReports = "traffic_daily=date,sessionDefaultChannelGroup|sessions,totalUsers,newUsers,screenPageViews,conversions";
    public ConnectorDescriptor Descriptor { get; } = new(Key, "Google Analytics 4", SaasConnector.Category, ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.IncrementalRead,
        [
            new("propertyId", "Property ID", FieldKind.Text, Required: true, Placeholder: "123456789", Help: "Admin › Property settings. Add the service account's e-mail to the property as a Viewer."),
            new("secret", "Service account key (JSON)", FieldKind.Secret),
            new("reports", "Reports (name=dimensions|metrics, one per line)", FieldKind.Text, Default: DefaultReports,
                Help: "Dimension and metric API names, comma-separated. Include date to load day by day."),
            new("startDate", "Load from", FieldKind.Text, Default: "2023-01-01", Help: "First day of a full load (yyyy-MM-dd)."),
        ], [], "Google Analytics 4 reports (Data API) with a service account; incremental by date.");

    public sealed record Report(string Name, IReadOnlyList<string> Dimensions, IReadOnlyList<string> Metrics);

    public static IReadOnlyList<Report> Reports(ConnectorContext c)
    {
        var list = new List<Report>();
        foreach (var line in c.Get("reports", DefaultReports).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Regex.Match(line, @"^([A-Za-z][A-Za-z0-9_]{0,79})\s*=\s*([^|]*)\|(.+)$");
            if (!m.Success) throw new ArgumentException($"'{line}' should be name=dimensions|metrics.");
            static List<string> Names(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(n => Regex.IsMatch(n, "^[A-Za-z][A-Za-z0-9_:]*$") ? n : throw new ArgumentException($"'{n}' is not a GA4 API name.")).ToList();
            var dims = Names(m.Groups[2].Value); var mets = Names(m.Groups[3].Value);
            if (mets.Count == 0) throw new ArgumentException($"Report {m.Groups[1].Value} needs at least one metric.");
            if (dims.Count > 9 || mets.Count > 10) throw new ArgumentException($"Report {m.Groups[1].Value}: GA4 allows up to 9 dimensions and 10 metrics.");
            list.Add(new(m.Groups[1].Value, dims, mets));
        }
        return list.Count > 0 ? list : throw new ArgumentException("Add at least one report.");
    }

    static string Property(ConnectorContext c) => Regex.IsMatch(c.Get("propertyId"), @"^\d{5,15}$") ? c.Get("propertyId") : throw new ArgumentException("The property ID is a number, such as 123456789.");

    static async Task<HttpClient> ClientAsync(ConnectorContext c, CancellationToken ct)
    {
        var baseUrl = c.Get("apiBaseUrl").Length > 0 ? c.Get("apiBaseUrl").TrimEnd('/') + "/" : "https://analyticsdata.googleapis.com/";
        var inner = new ConnectorContext(new Dictionary<string, string> { ["auth"] = RestConnector.GoogleServiceAccount, ["scope"] = "https://www.googleapis.com/auth/analytics.readonly" }, c.Secret, c.Timeout);
        return await RestConnector.CreateClientAsync(inner, new Uri(baseUrl), ct);
    }

    /// <summary>The runReport request for one page; pure so it is tested.</summary>
    public static JsonObject Request(Report r, string start, int offset, int limit) => new()
    {
        ["dateRanges"] = new JsonArray(new JsonObject { ["startDate"] = start, ["endDate"] = "today" }),
        ["dimensions"] = new JsonArray(r.Dimensions.Select(d => (JsonNode)new JsonObject { ["name"] = d }).ToArray()),
        ["metrics"] = new JsonArray(r.Metrics.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()),
        ["limit"] = limit, ["offset"] = offset, ["keepEmptyRows"] = false,
        ["orderBys"] = r.Dimensions.Contains("date") ? new JsonArray(new JsonObject { ["dimension"] = new JsonObject { ["dimensionName"] = "date" } }) : null,
    };

    public static List<SourceColumn> Columns(Report r) =>
        [.. r.Dimensions.Select(d => d == "date" ? new SourceColumn("date", new ColumnType(CanonicalType.Date), false, "date", true) : new SourceColumn(d, ColumnType.Text(500), true, "dimension", true)),
         .. r.Metrics.Select(m => new SourceColumn(m, new ColumnType(CanonicalType.Double), true, "metric", true))];

    /// <summary>A Data API row as values in column order (dates from yyyyMMdd, metrics as numbers).</summary>
    public static object?[] Row(Report r, JsonElement row)
    {
        var values = new object?[r.Dimensions.Count + r.Metrics.Count];
        var dims = row.GetProperty("dimensionValues").EnumerateArray().ToList();
        var mets = row.GetProperty("metricValues").EnumerateArray().ToList();
        for (var i = 0; i < r.Dimensions.Count; i++)
        {
            var v = dims[i].GetProperty("value").GetString();
            values[i] = r.Dimensions[i] == "date" && DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : v;
        }
        for (var j = 0; j < r.Metrics.Count; j++)
            values[r.Dimensions.Count + j] = double.TryParse(mets[j].GetProperty("value").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null;
        return values;
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var r = Reports(context)[0];
        using var http = await ClientAsync(context, ct);
        var (status, body) = await ApiTableWriter.SendJsonAsync(http, HttpMethod.Post, $"v1beta/properties/{Property(context)}:runReport", Request(r, "7daysAgo", 0, 1), ct);
        if (status != 200) throw new InvalidOperationException($"Google Analytics answered {status}: {body}");
        return new(true, $"Connected to property {Property(context)}; report '{r.Name}' has {(body.TryGetProperty("rowCount", out var n) ? n.GetInt32() : 0):N0} row(s) for the last 7 days.");
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct) =>
        Task.FromResult(new DiscoveryResult(Reports(context).Select(r => new CatalogObject(r.Name, r.Name, "Report", "Google Analytics 4", null, r.Dimensions.Count + r.Metrics.Count)).ToList(), false));

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("Google Analytics reports are defined on the connection, not by SQL.");
        var r = Reports(context).FirstOrDefault(x => x.Name.Equals(objectPath, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"'{objectPath}' is not a report of this connection.");
        var start = context.Get("startDate", "2023-01-01");
        if (!DateTime.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new ArgumentException("'Load from' must be a date as yyyy-MM-dd.");
        var pushed = options.HasFilter && options.FilterColumn == "date" && r.Dimensions.Contains("date") && options.FilterAfter is DateTime after;
        // Days are re-read from the last loaded day (GA4 keeps refining recent days); the agent keeps only newer rows.
        if (pushed) start = ((DateTime)options.FilterAfter!).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var http = await ClientAsync(context, ct);
        return new Reader(http, r, $"v1beta/properties/{Property(context)}:runReport", start, options.MaxRows, false);
    }

    private sealed class Reader(HttpClient http, Report report, string path, string start, long? max, bool filtered) : IRowReader
    {
        public IReadOnlyList<SourceColumn> Columns { get; } = GoogleAnalyticsConnector.Columns(report);
        public bool FilterPushedDown => filtered;
        public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            const int limit = 100_000;
            long sent = 0;
            for (var offset = 0; ; offset += limit)
            {
                var (status, body) = await ApiTableWriter.SendJsonAsync(http, HttpMethod.Post, path, Request(report, start, offset, (int)Math.Min(limit, max ?? limit)), ct);
                if (status != 200) throw new InvalidOperationException($"Google Analytics answered {status}: {body}");
                var rows = body.TryGetProperty("rows", out var rs) ? rs.EnumerateArray().ToList() : [];
                foreach (var row in rows)
                {
                    if (max is { } m && sent >= m) yield break;
                    sent++;
                    yield return Row(report, row);
                }
                var total = body.TryGetProperty("rowCount", out var rc) ? rc.GetInt32() : 0;
                if (rows.Count == 0 || offset + rows.Count >= total) yield break;
            }
        }
        public ValueTask DisposeAsync() { http.Dispose(); return ValueTask.CompletedTask; }
    }
}
