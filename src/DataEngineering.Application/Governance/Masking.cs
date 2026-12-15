using System.Collections.Concurrent;
using DataEngineering.Application.Pipelines;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Profiling;

namespace DataEngineering.Application.Governance;

/// <summary>
/// Hides values of sensitive columns from people who are not allowed to see them. A column is sensitive when the catalog
/// says so, or (unless the catalog explicitly says it is not) when the profiler flagged it or its name looks personal
/// (email, phone, Emirates ID, passport, IBAN, salary…). Administrators and users with "can see sensitive data" see real
/// values, and those views are audited (at most once per user and object every 10 minutes).
/// Masking is applied where data is shown or exported: previews, the Prepare grid, charts, Ask your data and profiles.
/// Columns are matched by name; a value derived into a new column by a pipeline step is not traced back to its source.
/// </summary>
public sealed class SensitiveDataService(AccessGuard guard, ICatalogRepository catalog, IProfileStore profiles, AuditWriter audit)
{
    public const string Mask = "••••";
    private static readonly ConcurrentDictionary<string, DateTime> Audited = new();

    public async Task<bool> CanSeeAsync(CancellationToken ct = default) => !ActingUser.MaskSensitive && SensitiveAccess.Allowed(await guard.CurrentAsync(ct));

    /// <summary>The sensitive columns among <paramref name="names"/> for one object (a query reads with the whole connection's flags).</summary>
    public async Task<IReadOnlyList<string>> ColumnsAsync(Guid connectionId, string objectPath, IEnumerable<string> names, CancellationToken ct = default)
    {
        var isQuery = string.IsNullOrWhiteSpace(objectPath) || objectPath == "(query)";
        bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        var entries = (await catalog.ListAsync(ct)).Where(e => e.ConnectionId == connectionId && (isQuery || Same(e.ObjectPath, objectPath))).ToList();
        var profs = (await profiles.ListAsync(ct)).Where(p => p.ConnectionId == connectionId && (isQuery || Same(p.ObjectPath, objectPath))).ToList();
        var explicitly = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in entries.SelectMany(e => e.Columns).Where(c => c.Sensitive is not null))
            explicitly[c.Name] = explicitly.GetValueOrDefault(c.Name) || c.Sensitive!.Value;
        var flagged = profs.SelectMany(p => p.Columns).Where(c => c.Flags.HasFlag(ColumnFlags.Sensitive)).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Where(n => explicitly.TryGetValue(n, out var e) ? e : flagged.Contains(n) || ProfileEngine.LooksSensitive(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Masks one value: an email keeps its first letter and domain, a long number keeps its last 4 digits, everything else becomes ••••.</summary>
    public static object? MaskValue(object? v)
    {
        if (v is null) return null;
        var s = v is string str ? str : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        if (s.Length == 0) return s;
        if (v is string)
        {
            var at = s.IndexOf('@');
            if (at > 0 && at < s.Length - 1 && s.IndexOf('.', at) > at) return s[0] + Mask + s[at..];
            // Phone, card, IBAN and ID numbers keep their last 4 digits (enough to tell them apart); names and text keep nothing.
            var digits = s.Where(char.IsDigit).ToArray();
            if (digits.Length >= 8 && digits.Length * 2 >= s.Count(char.IsLetterOrDigit)) return Mask + new string(digits[^4..]);
        }
        return Mask;
    }

    /// <summary>Returns copies of the rows with the given column positions masked (the input is never changed).</summary>
    public static IReadOnlyList<object?[]> MaskRows(IReadOnlyList<object?[]> rows, IReadOnlyList<int> positions)
    {
        if (positions.Count == 0) return rows;
        var list = new List<object?[]>(rows.Count);
        foreach (var r in rows)
        {
            var copy = (object?[])r.Clone();
            foreach (var i in positions) if (i < copy.Length) copy[i] = MaskValue(copy[i]);
            list.Add(copy);
        }
        return list;
    }

    /// <summary>Masks rows read from one object for the current user. Returns the masked column names (empty when the user may see them).</summary>
    public async Task<(IReadOnlyList<object?[]> Rows, IReadOnlyList<string> Masked)> ApplyAsync(Guid connectionId, string objectPath, IReadOnlyList<string> names,
        IReadOnlyList<object?[]> rows, CancellationToken ct = default)
    {
        var sensitive = await ColumnsAsync(connectionId, objectPath, names, ct);
        if (sensitive.Count == 0) return (rows, []);
        var user = await guard.CurrentAsync(ct);
        if (!ActingUser.MaskSensitive && SensitiveAccess.Allowed(user))
        {
            await AuditViewAsync(user!, objectPath, sensitive, ct);
            return (rows, []);
        }
        var pos = names.Select((n, i) => (n, i)).Where(x => sensitive.Contains(x.n, StringComparer.OrdinalIgnoreCase)).Select(x => x.i).ToList();
        return (MaskRows(rows, pos), sensitive);
    }

    public async Task<(PreviewResult Result, IReadOnlyList<string> Masked)> ApplyAsync(Guid connectionId, string objectPath, PreviewResult p, CancellationToken ct = default)
    {
        var (rows, masked) = await ApplyAsync(connectionId, objectPath, p.Columns.Select(c => c.Name).ToList(), p.Rows, ct);
        return (masked.Count == 0 ? p : new PreviewResult(p.Columns, rows.ToList()), masked);
    }

    /// <summary>
    /// The sensitive columns of a pipeline among <paramref name="names"/> (and its source columns): flagged at the source,
    /// renamed from a flagged source column by the mapping, or flagged on an object a lookup or union step reads.
    /// Used both to mask previews and to keep sensitive values out of LLM prompts, whoever the user is.
    /// </summary>
    public async Task<HashSet<string>> PipelineColumnsAsync(PipelineDefinition d, IReadOnlyList<string> names, CancellationToken ct = default)
    {
        var sourceNames = d.Columns.Select(c => c.SourceName).Concat(names).ToList();
        // Free-form SQL can alias a protected column or combine several source objects.
        // Without verified projection lineage, treat every result as restricted.
        if (d.Source.IsQuery) return sourceNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sensitive = new HashSet<string>(await ColumnsAsync(d.Source.ConnectionId, d.Source.ObjectPath, sourceNames, ct), StringComparer.OrdinalIgnoreCase);
        foreach (var m in d.Columns.Where(m => sensitive.Contains(m.SourceName))) sensitive.Add(m.TargetName.Trim());
        var steps = d.Steps.Concat(d.Branches.Where(b => b.Enabled).SelectMany(b => b.Steps));
        var objects = steps.Where(s => s.Enabled && s.Other is { BranchId: null }).Select(s => s.Other!)
            .GroupBy(o => (o.ConnectionId, o.ObjectPath));
        foreach (var group in objects)
        {
            var fields = group.SelectMany(o => o.Columns).Select(c => c.Name).Concat(names).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var field in await ColumnsAsync(group.Key.ConnectionId, group.Key.ObjectPath, fields, ct))
            {
                sensitive.Add(field);
                sensitive.Add($"{group.Key.ObjectPath}.{field}");
            }
        }
        return sensitive;
    }

    /// <summary>
    /// Masks a pipeline's output preview: a column is masked when the source, or an object read by a lookup or union step,
    /// marks a column of the same name sensitive, or when the mapping renamed a sensitive source column to it.
    /// </summary>
    public async Task<(OutputPreview Result, IReadOnlyList<string> Masked)> ApplyAsync(PipelineDefinition d, OutputPreview p, CancellationToken ct = default)
    {
        var names = p.Columns.Select(c => c.Name).ToList();
        var sensitive = await PipelineColumnsAsync(d, names, ct);
        var hit = p.Columns.Where(c => sensitive.Contains(c.Name) || c.Sources.Any(sensitive.Contains)).Select(c => c.Name).ToList();
        if (hit.Count == 0) return (p, []);
        var user = await guard.CurrentAsync(ct);
        if (!ActingUser.MaskSensitive && SensitiveAccess.Allowed(user)) { await AuditViewAsync(user!, d.Name, hit, ct); return (p, []); }
        var pos = p.Columns.Select((c, i) => (c, i)).Where(x => hit.Contains(x.c.Name, StringComparer.OrdinalIgnoreCase)).Select(x => x.i).ToList();
        return (p with { Rows = MaskRows(p.Rows, pos) }, hit);
    }

    /// <summary>Hides minimum, maximum and top values of sensitive columns in a profile shown to a user without access.</summary>
    public async Task<ObjectProfile> ApplyAsync(ObjectProfile p, CancellationToken ct = default)
    {
        var sensitive = await ColumnsAsync(p.ConnectionId, p.ObjectPath, p.Columns.Select(c => c.Name), ct);
        if (sensitive.Count == 0) return p;
        var user = await guard.CurrentAsync(ct);
        if (SensitiveAccess.Allowed(user)) { await AuditViewAsync(user!, p.ObjectPath, sensitive, ct); return p; }
        var copy = System.Text.Json.JsonSerializer.Deserialize<ObjectProfile>(System.Text.Json.JsonSerializer.Serialize(p))!;
        foreach (var c in copy.Columns.Where(c => sensitive.Contains(c.Name, StringComparer.OrdinalIgnoreCase)))
        {
            c.Min = c.Min is null ? null : Mask;
            c.Max = c.Max is null ? null : Mask;
            c.TopValues = c.TopValues.Select(v => v with { Value = MaskValue(v.Value)?.ToString() ?? Mask }).ToList();
        }
        return copy;
    }

    private async Task AuditViewAsync(AppUser user, string target, IReadOnlyList<string> cols, CancellationToken ct)
    {
        var key = $"{TenantContext.Current}|{user.Id:N}|{target}";
        var now = DateTime.UtcNow;
        if (Audited.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(10)) return;
        Audited[key] = now;
        if (Audited.Count > 5000) foreach (var old in Audited.Where(x => now - x.Value > TimeSpan.FromMinutes(10)).ToList()) Audited.TryRemove(old.Key, out _);
        await audit.WriteAsync(user.UserName, "sensitive.view", target, "unmasked: " + string.Join(", ", cols), ct: ct);
    }
}
