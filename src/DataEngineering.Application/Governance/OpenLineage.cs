using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

/// <summary>
/// OpenLineage 2.0 run events for pipelines: the job, its input and output datasets with their schemas, column lineage
/// from the mappings, the rows written, and the error of a failed run. Dataset namespaces follow the OpenLineage naming
/// conventions (mssql://host:port, postgres://host:port, snowflake://account…), so the same table seen by other tools
/// joins up in the lineage graph. Pure, so it is tested without an endpoint.
/// </summary>
public static class OpenLineage
{
    public const string SchemaUrl = "https://openlineage.io/spec/2-0-2/OpenLineage.json#/$defs/RunEvent";
    public static string Producer => $"https://github.com/dataforge/dataforge/v{typeof(OpenLineage).Assembly.GetName().Version?.ToString(3) ?? "1"}";
    const string Facets = "https://openlineage.io/spec/facets/";

    static JsonObject Facet(string name, JsonObject body)
    {
        body["_producer"] = Producer;
        body["_schemaURL"] = $"{Facets}1-0-1/{name}.json#/$defs/{name}";
        return body;
    }

    /// <summary>Namespace and name of a dataset as OpenLineage names it.</summary>
    public static (string Namespace, string Name) Dataset(Connection? c, string objectPath)
    {
        if (c is null) return ("dataforge", objectPath);
        string S(string k) => c.Settings.GetValueOrDefault(k) ?? "";
        string HostPort(string hostKey, string defPort) => $"{S(hostKey)}:{(S("port").Length > 0 ? S("port") : defPort)}";
        var db = S("database");
        string Qualified(string sep = ".") => db.Length > 0 && !objectPath.StartsWith(db + ".", StringComparison.OrdinalIgnoreCase) ? db + sep + objectPath : objectPath;
        return c.ConnectorKey switch
        {
            "sqlserver" => ($"mssql://{(S("server").Length > 0 ? S("server").Replace(",", ":") : HostPort("host", "1433"))}", Qualified()),
            "postgresql" => ($"postgres://{HostPort("host", "5432")}", Qualified()),
            "mysql" => ($"mysql://{HostPort("host", "3306")}", Qualified()),
            "oracle" => ($"oracle://{HostPort("host", "1521")}", objectPath),
            "snowflake" => ($"snowflake://{S("account").ToLowerInvariant()}", Qualified()),
            "fabric" => ($"mssql://{S("server")}:1433", Qualified()),
            "csv" or "excel" or "json" or "parquet" => ("file", S("originalName").Length > 0 ? S("originalName") : objectPath),
            "csvexport" => ("file", $"{S("folder")}/{objectPath}"),
            _ => ($"{c.ConnectorKey}://{c.Name}", objectPath),
        };
    }

    public static JsonObject RunEvent(string eventType, RunRecord run, PipelineDefinition p, Connection? source, Connection? target, string jobNamespace, DateTimeOffset at)
    {
        var (inNs, inName) = Dataset(source, p.Source.IsQuery ? $"query:{p.Name}" : p.Source.ObjectPath);
        var targetPath = target?.ConnectorKey == "csvexport" ? p.Target.Table : string.IsNullOrEmpty(p.Target.Schema) ? p.Target.Table : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table);
        var (outNs, outName) = Dataset(target, targetPath);
        var mapped = p.Columns.Where(c => c.Include).ToList();
        var input = new JsonObject
        {
            ["namespace"] = inNs, ["name"] = inName,
            ["facets"] = new JsonObject
            {
                ["schema"] = Facet("SchemaDatasetFacet", new JsonObject
                {
                    ["fields"] = new JsonArray(mapped.Select(c => (JsonNode)new JsonObject { ["name"] = c.SourceName, ["type"] = c.SourceType }).ToArray()),
                }),
            },
        };
        var columnLineage = new JsonObject();
        foreach (var c in mapped)
            columnLineage[c.TargetName] = new JsonObject
            {
                ["inputFields"] = new JsonArray(new JsonObject
                {
                    ["namespace"] = inNs, ["name"] = inName, ["field"] = c.SourceName,
                    ["transformations"] = new JsonArray(new JsonObject { ["type"] = "DIRECT", ["subtype"] = c.SourceName == c.TargetName ? "IDENTITY" : "TRANSFORMATION" }),
                }),
            };
        var output = new JsonObject
        {
            ["namespace"] = outNs, ["name"] = outName,
            ["facets"] = new JsonObject
            {
                ["schema"] = Facet("SchemaDatasetFacet", new JsonObject
                {
                    ["fields"] = new JsonArray(mapped.Select(c => (JsonNode)new JsonObject { ["name"] = c.TargetName, ["type"] = c.TargetType.ToString() }).ToArray()),
                }),
                ["columnLineage"] = Facet("ColumnLineageDatasetFacet", new JsonObject { ["fields"] = columnLineage }),
            },
        };
        if (eventType == "COMPLETE") output["outputFacets"] = new JsonObject { ["outputStatistics"] = Facet("OutputStatisticsOutputDatasetFacet", new JsonObject { ["rowCount"] = run.RowsWritten }) };
        var runFacets = new JsonObject
        {
            ["processing_engine"] = Facet("ProcessingEngineRunFacet", new JsonObject { ["version"] = Producer.Split("/v").Last(), ["name"] = "Daxora ETL" }),
        };
        if (eventType == "FAIL" && run.Error.Length > 0)
            runFacets["errorMessage"] = Facet("ErrorMessageRunFacet", new JsonObject { ["message"] = run.Error.Length > 2000 ? run.Error[..2000] : run.Error, ["programmingLanguage"] = "C#" });
        var jobFacets = new JsonObject
        {
            ["jobType"] = Facet("JobTypeJobFacet", new JsonObject { ["processingType"] = p.StreamSeconds is null ? "BATCH" : "STREAMING", ["integration"] = "DATAFORGE", ["jobType"] = "JOB" }),
        };
        if (p.Description.Length > 0) jobFacets["documentation"] = Facet("DocumentationJobFacet", new JsonObject { ["description"] = p.Description });
        if (p.Source.IsQuery) jobFacets["sql"] = Facet("SQLJobFacet", new JsonObject { ["query"] = p.Source.Query });
        return new JsonObject
        {
            ["eventType"] = eventType,
            ["eventTime"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["producer"] = Producer,
            ["schemaURL"] = SchemaUrl,
            ["run"] = new JsonObject { ["runId"] = run.Id.ToString(), ["facets"] = runFacets },
            ["job"] = new JsonObject { ["namespace"] = jobNamespace, ["name"] = p.Name, ["facets"] = jobFacets },
            ["inputs"] = new JsonArray(input),
            ["outputs"] = new JsonArray(output),
        };
    }

    public static async Task SendAsync(HttpClient http, string endpoint, string? apiKey, JsonNode evt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(apiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"The lineage endpoint answered {(int)resp.StatusCode}: {(text.Length > 200 ? text[..200] + "…" : text)}");
        }
    }
}

/// <summary>Settings, a test event, a full export, and sending events as runs finish (never failing a run).</summary>
public sealed class LineageExportService(ISettingsStore settings, IPipelineRepository pipelines, IConnectionRepository connections, ISecretProtector secrets,
    AccessGuard guard, AuditWriter audit, Platform.ProjectService projects)
{
    public static Func<HttpClient> NewClient = () => new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<LineageExportSettings> GetAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        return (await settings.GetAsync(ct)).Lineage;
    }

    public async Task SaveAsync(bool enabled, string endpoint, string ns, string? newApiKey, bool clearApiKey, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        endpoint = endpoint.Trim();
        if (enabled && (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")))
            throw new ValidationException("Enter the OpenLineage endpoint as an http or https address, such as http://marquez:5000/api/v1/lineage.");
        ns = Text.Clean(ns);
        if (ns.Length is 0 or > 100) throw new ValidationException("Enter a namespace (1 to 100 characters), such as dataforge.");
        var all = await settings.GetAsync(ct);
        all.Lineage.Enabled = enabled; all.Lineage.Endpoint = endpoint; all.Lineage.Namespace = ns;
        if (clearApiKey) all.Lineage.ProtectedApiKey = null;
        else if (!string.IsNullOrEmpty(newApiKey)) all.Lineage.ProtectedApiKey = secrets.Protect(newApiKey);
        await settings.SaveAsync(all, ct);
        await audit.WriteAsync(admin.UserName, "lineage.settings", "OpenLineage", enabled ? $"on → {endpoint}" : "off", ct: ct);
    }

    /// <summary>Sends one COMPLETE event for a pipeline as it is defined now (marked as a test run).</summary>
    public async Task<string> SendTestAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        var all = (await settings.GetAsync(ct)).Lineage;
        if (all.Endpoint.Length == 0) throw new ValidationException("Save the endpoint first.");
        var evt = await EventForAsync(pipelineId, null, "COMPLETE", all.Namespace, ct);
        using var http = NewClient();
        await OpenLineage.SendAsync(http, all.Endpoint, Key(all), evt, ct);
        return $"Sent a test event for {evt["job"]!["name"]} to {all.Endpoint}.";
    }

    /// <summary>One COMPLETE event per pipeline, as JSON lines (for tools that import files).</summary>
    public async Task<string> ExportAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var ns = (await settings.GetAsync(ct)).Lineage.Namespace;
        var scope = await projects.ScopeAsync(ct);
        var definitions = (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).OrderBy(p => p.Name);
        var connectionMap = (await connections.ListAsync(ct)).ToDictionary(c => c.Id);
        var sb = new StringBuilder();
        foreach (var p in definitions)
        {
            ct.ThrowIfCancellationRequested();
            var run = new RunRecord { PipelineId = p.Id, PipelineName = p.Name, Trigger = "lineage export" };
            var evt = OpenLineage.RunEvent("COMPLETE", run, p, connectionMap.GetValueOrDefault(p.Source.ConnectionId),
                connectionMap.GetValueOrDefault(p.Target.ConnectionId), ns, DateTimeOffset.UtcNow);
            sb.Append(evt.ToJsonString()).Append('\n');
        }
        return sb.ToString();
    }

    async Task<JsonObject> EventForAsync(Guid pipelineId, RunRecord? run, string type, string ns, CancellationToken ct)
    {
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        run ??= new RunRecord { PipelineId = p.Id, PipelineName = p.Name, Trigger = "lineage export" };
        return OpenLineage.RunEvent(type, run, p, await connections.GetAsync(p.Source.ConnectionId, ct), await connections.GetAsync(p.Target.ConnectionId, ct), ns, run.EndedAt ?? DateTimeOffset.UtcNow);
    }

    string? Key(LineageExportSettings s) => s.ProtectedApiKey is null ? null : secrets.Unprotect(s.ProtectedApiKey);

    /// <summary>After a run: COMPLETE or FAIL to the endpoint. Problems are recorded on the settings page, never on the run.</summary>
    internal async Task OnRunFinishedAsync(RunRecord run, RunStatus status, CancellationToken ct)
    {
        var all = await settings.GetAsync(ct);
        var s = all.Lineage;
        if (!s.Enabled || s.Endpoint.Length == 0 || status is not (RunStatus.Succeeded or RunStatus.Failed)) return;
        try
        {
            var evt = await EventForAsync(run.PipelineId, run, status == RunStatus.Succeeded ? "COMPLETE" : "FAIL", s.Namespace, ct);
            using var http = NewClient();
            await OpenLineage.SendAsync(http, s.Endpoint, Key(s), evt, ct);
            s.LastSentAt = DateTimeOffset.UtcNow;
            if (s.LastError.Length > 0 && s.LastErrorAt < DateTimeOffset.UtcNow.AddHours(-1)) s.LastError = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotFoundException)
        {
            s.LastError = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message;
            s.LastErrorAt = DateTimeOffset.UtcNow;
        }
        await settings.SaveAsync(all, ct);
    }
}
