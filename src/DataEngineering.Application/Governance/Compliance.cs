using System.Text;
using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;

namespace DataEngineering.Application.Governance;

/// <summary>One personal-data column: where it is, what kind it is, and where pipelines copy it.</summary>
public sealed record PersonalDataRow(Guid ConnectionId, string Connection, string Object, string Column, string Category, string Classification, string FlowsTo);

public sealed record PersonMatch(string Connection, string Object, IReadOnlyList<string> Columns, long Matches, long RowsScanned, bool Truncated);

public sealed record PersonSearch(string Kind, IReadOnlyList<PersonMatch> Found, IReadOnlyList<string> NotSearched, int TablesSearched);

/// <summary>
/// Compliance pack: the personal-data map (UAE PDPL record of processing: which columns hold personal data, of what kind,
/// how classified, and where pipelines copy them) and a data-subject locator ("where do we hold this person's data?").
/// </summary>
public sealed class ComplianceService(IConnectionRepository connections, IPipelineRepository pipelines, ICatalogRepository catalog, IProfileStore profiles,
    SensitiveDataService sensitive, Pipelines.PipelineAppService reader, ISettingsStore settings, AccessGuard guard, AuditWriter audit)
{
    public const int MaxTables = 25;
    public const int RowsPerTable = 200_000;

    public async Task<IReadOnlyList<PersonalDataRow>> MapAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        var scheme = (await settings.GetAsync(ct)).Organization.ClassificationScheme;
        var conns = (await connections.ListAsync(ct)).ToDictionary(c => c.Id);
        var entries = await catalog.ListAsync(ct);
        var defs = await pipelines.ListAsync(ct);
        // Every object we know the columns of: profiled objects and pipeline sources.
        var objects = new Dictionary<(Guid, string), HashSet<string>>();
        void Add(Guid c, string o, IEnumerable<string> cols)
        {
            if (!objects.TryGetValue((c, o), out var set)) objects[(c, o)] = set = new(StringComparer.OrdinalIgnoreCase);
            set.UnionWith(cols);
        }
        foreach (var p in await profiles.ListAsync(ct)) Add(p.ConnectionId, p.ObjectPath, p.Columns.Select(c => c.Name));
        foreach (var d in defs.Where(d => !d.Source.IsQuery)) Add(d.Source.ConnectionId, d.Source.ObjectPath, d.Columns.Select(c => c.SourceName));
        var rows = new List<PersonalDataRow>();
        foreach (var ((cid, obj), cols) in objects)
        {
            if (!conns.TryGetValue(cid, out var conn)) continue;
            var flagged = await sensitive.ColumnsAsync(cid, obj, cols.ToList(), ct);
            var cls = entries.FirstOrDefault(e => e.ConnectionId == cid && string.Equals(e.ObjectPath, obj, StringComparison.OrdinalIgnoreCase))?.Classification ?? DataClassification.Unclassified;
            foreach (var col in flagged.OrderBy(x => x))
            {
                var flows = defs.Where(d => d.Source.ConnectionId == cid && string.Equals(d.Source.ObjectPath, obj, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(d => d.Columns.Where(m => m.Include && string.Equals(m.SourceName, col, StringComparison.OrdinalIgnoreCase))
                        .Select(m => $"{d.Name} → {(conns.TryGetValue(d.Target.ConnectionId, out var t) ? t.Name : "?")}/{d.Target.Schema}.{d.Target.Table}.{m.TargetName}"))
                    .ToList();
                rows.Add(new(cid, conn.Name, obj, col, PersonalData.Category(col), ClassificationLabels.Label(cls, scheme), string.Join("; ", flows)));
            }
        }
        return rows.OrderBy(r => r.Connection).ThenBy(r => r.Object).ThenBy(r => r.Column).ToList();
    }

    public static string ToCsv(IReadOnlyList<PersonalDataRow> rows)
    {
        static string Q(string s) => s.IndexOfAny([',', '"', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder("Connection,Object,Column,Category,Classification,Copied to\n");
        foreach (var r in rows) sb.Append(string.Join(",", new[] { r.Connection, r.Object, r.Column, r.Category, r.Classification, r.FlowsTo }.Select(Q))).Append('\n');
        return sb.ToString();
    }

    /// <summary>What kind of identifier was entered, and its comparable form.</summary>
    public static (string Kind, string Key) Identify(string value)
    {
        var v = value.Trim();
        if (UaeChecks.IsEmiratesId(v)) return ("Emirates ID", new string(v.Where(char.IsAsciiDigit).ToArray()));
        if (UaeChecks.Mobile(v) is { } m) return ("UAE mobile", m);
        if (v.Contains('@') && v.IndexOf('.', v.IndexOf('@')) > 0) return ("E-mail", v.ToLowerInvariant());
        return ("Text", v.ToLowerInvariant());
    }

    private static string? Comparable(object? cell, string kind) => cell is null ? null : Convert.ToString(cell, System.Globalization.CultureInfo.InvariantCulture) is not { Length: > 0 } s ? null : kind switch
    {
        "Emirates ID" => new string(s.Where(char.IsAsciiDigit).ToArray()),
        "UAE mobile" => UaeChecks.Mobile(s),
        _ => s.Trim().ToLowerInvariant(),
    };

    private static bool Fits(string category, string kind) => kind switch
    {
        "Emirates ID" => category == "Identity document",
        "UAE mobile" or "E-mail" => category == "Contact",
        _ => category is "Name" or "Contact" or "Identity document" or "Personal",
    };

    /// <summary>Searches the personal-data columns that fit the identifier, in readable source objects. The value itself is never logged.</summary>
    public async Task<PersonSearch> FindPersonAsync(string value, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < 4) throw new ValidationException("Enter an e-mail, UAE mobile number, Emirates ID or a name (at least 4 characters).");
        var (kind, key) = Identify(value);
        var map = await MapAsync(ct);
        var conns = (await connections.ListAsync(ct)).ToDictionary(c => c.Id);
        var targets = map.Where(r => Fits(r.Category, kind)).GroupBy(r => (r.ConnectionId, r.Object)).ToList();
        var found = new List<PersonMatch>();
        var skipped = new List<string>();
        var searched = 0;
        foreach (var g in targets)
        {
            var label = $"{g.First().Connection} / {g.Key.Object}";
            if (searched >= MaxTables) { skipped.Add($"{label} (limit of {MaxTables} tables per search)"); continue; }
            if (!conns.TryGetValue(g.Key.ConnectionId, out var c) || !c.CanRead || c.IsDisabled) { skipped.Add($"{label} (not a readable source)"); continue; }
            try
            {
                var data = await reader.ReadApprovedAsync(g.Key.ConnectionId, g.Key.Object, null, RowsPerTable + 1, ct);
                searched++;
                var idx = g.Select(r => data.Columns.ToList().FindIndex(x => string.Equals(x.Name, r.Column, StringComparison.OrdinalIgnoreCase))).Where(i => i >= 0).ToList();
                var hitCols = new HashSet<string>();
                long hits = 0;
                foreach (var row in data.Rows.Take(RowsPerTable))
                {
                    var hit = false;
                    foreach (var i in idx)
                        if (Comparable(row[i], kind) is { } cell && (kind == "Text" ? cell.Contains(key) : cell == key)) { hit = true; hitCols.Add(data.Columns[i].Name); }
                    if (hit) hits++;
                }
                if (hits > 0) found.Add(new(g.First().Connection, g.Key.Object, hitCols.Order().ToList(), hits, Math.Min(data.Rows.Count, RowsPerTable), data.Rows.Count > RowsPerTable));
            }
            catch (AppException ex) { skipped.Add($"{label} ({ex.Message})"); }
        }
        await audit.WriteAsync(admin.UserName, "compliance.person-search", kind, $"{found.Count} table(s) with matches, {searched} searched", ct: ct);
        return new(kind, found, skipped, searched);
    }
}
