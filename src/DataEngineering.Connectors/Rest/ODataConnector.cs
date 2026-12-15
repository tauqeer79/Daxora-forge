using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>
/// OData v4 services (Dynamics, SAP Gateway, SharePoint, Business Central…): entity sets from the service document,
/// server paging through @odata.nextLink, $top for previews and $filter for incremental loads.
/// </summary>
public sealed class ODataConnector : IConnector, ISourceConnector
{
    public const string Key = "odata";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "OData", "API", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.IncrementalRead,
        [
            new("baseUrl", "Service root URL", FieldKind.Url, Required: true, Placeholder: "https://erp.corp.local/odata/v4/"),
            new("auth", "Authentication", FieldKind.Choice, Default: RestConnector.None, Choices: [RestConnector.None, RestConnector.Bearer, RestConnector.Basic, RestConnector.OAuthClient]),
            new("username", "Username", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.Basic),
            new("tokenUrl", "OAuth token URL", FieldKind.Url, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("clientId", "OAuth client ID", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("scope", "OAuth scope", FieldKind.Text, VisibleWhen: "auth=" + RestConnector.OAuthClient),
            new("secret", "Token, password or client secret", FieldKind.Secret),
            new("pageSize", "Preferred page size", FieldKind.Number, Default: "1000"),
        ],
        [],
        "OData v4 services: entity sets become objects; server-driven paging.");

    private static Uri Base(ConnectorContext c)
    {
        if (!Uri.TryCreate(c.Get("baseUrl").TrimEnd('/') + "/", UriKind.Absolute, out var b) || b.Scheme is not ("http" or "https"))
            throw new ArgumentException("Service root URL must be an absolute http or https address.");
        return b;
    }

    private static async Task<HttpClient> ClientAsync(ConnectorContext c, CancellationToken ct)
    {
        var http = await RestConnector.CreateClientAsync(c, Base(c), ct);
        http.DefaultRequestHeaders.TryAddWithoutValidation("OData-Version", "4.0");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Prefer", $"odata.maxpagesize={Math.Clamp(c.GetInt("pageSize") ?? 1000, 1, 10_000)}");
        return http;
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var sets = (await DiscoverAsync(context, ct)).Objects.Count;
        return new(true, $"Connected; the service lists {sets} entity set(s).", null, sw.Elapsed);
    }

    public async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        using var http = await ClientAsync(context, ct);
        var root = await RestConnector.GetJsonAsync(http, "", context, ct);
        if (!root.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("The service root did not return an OData service document (no 'value' array).");
        var list = v.EnumerateArray()
            .Where(e => !e.TryGetProperty("kind", out var k) || k.GetString() is "EntitySet" or null)
            .Select(e => e.GetProperty("name").GetString()!)
            .Select(n => new CatalogObject(n, n, "Entity set", null, null, null)).ToList();
        return new(list, false);
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("OData sources do not accept SQL queries.");
        if (objectPath.Contains('/') || objectPath.Contains('?')) throw new ArgumentException($"'{objectPath}' is not an entity set name.");
        var q = new List<string>();
        if (options.HasFilter) q.Add($"$filter={Uri.EscapeDataString($"{options.FilterColumn} gt {Literal(options.FilterAfter!)}")}&$orderby={Uri.EscapeDataString(options.FilterColumn!)}");
        if (options.MaxRows is > 0) q.Add($"$top={options.MaxRows}");
        var url = Uri.EscapeDataString(objectPath) + (q.Count > 0 ? "?" + string.Join("&", q) : "");
        var http = await ClientAsync(context, ct);
        try
        {
            var pages = Pages(http, context, url, ct).GetAsyncEnumerator(ct);
            var buffered = new List<JsonElement>();
            while (buffered.Count < RestConnector.SchemaSampleRecords && await pages.MoveNextAsync()) buffered.AddRange(pages.Current);
            var columns = RestConnector.InferColumns(buffered).Where(c => !c.Name.StartsWith("@odata", StringComparison.Ordinal)).ToList();
            return new RestRowReader(http, pages, buffered, columns, options.HasFilter, options.MaxRows);
        }
        catch { http.Dispose(); throw; }
    }

    internal static string Literal(object v) => v switch
    {
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
        string s => "'" + s.Replace("'", "''") + "'",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => "'" + v.ToString()!.Replace("'", "''") + "'",
    };

    private static async IAsyncEnumerable<List<JsonElement>> Pages(HttpClient http, ConnectorContext c, string first, [EnumeratorCancellation] CancellationToken ct)
    {
        string? next = first;
        for (var page = 0; next is not null && page < RestConnector.MaxPages; page++)
        {
            var root = await RestConnector.GetJsonAsync(http, next, c, ct);
            if (!root.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("The response has no 'value' array.");
            yield return v.EnumerateArray().ToList();
            next = null;
            if (root.TryGetProperty("@odata.nextLink", out var nl) && nl.GetString() is { Length: > 0 } link)
            {
                var abs = new Uri(http.BaseAddress!, link);
                if (!string.Equals(abs.Host, http.BaseAddress!.Host, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The service's next link points to another host ({abs.Host}); refusing to follow it.");
                next = abs.ToString();
            }
        }
    }
}
