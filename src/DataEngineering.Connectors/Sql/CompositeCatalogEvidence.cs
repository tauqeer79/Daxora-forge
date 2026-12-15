using System.Data.Common;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static class CompositeCatalogEvidence
{
    internal static async Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, Func<DbConnection> open, Func<string,string> quote, bool sqlServer, CancellationToken ct)
    {
        var count = sqlServer ? "COUNT_BIG" : "COUNT";
        if (key.Disabled || key.Untrusted || key.Columns.Count < 2) return null;
        string Table(string path)
        {
            var (schema, name) = ConnectorExtensions.SplitObjectPath(path);
            return quote(schema) + "." + quote(name);
        }
        var sourceColumns = key.Columns.Select(k => "s." + quote(k.Source)).ToArray();
        var groups = string.Join(", ", sourceColumns);
        var targetColumns = string.Join(", ", key.Columns.Select(k => "t." + quote(k.Target)));
        var projections = string.Join(", ", sourceColumns.Select((k, i) => $"{k} AS k{i}"));
        var nulls = string.Join(" OR ", key.Columns.Select((_, i) => $"g.k{i} IS NULL"));
        var matches = string.Join(" AND ", key.Columns.Select((k, i) => $"t.{quote(k.Target)} = g.k{i}"));
        await using var db = open();
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        cmd.CommandText = $"""
            WITH grouped AS (SELECT {projections}, {count}(*) AS n FROM {Table(path)} AS s GROUP BY {groups}),
            measured AS (SELECT g.n, CASE WHEN {nulls} THEN 0 ELSE 1 END AS usable,
                CASE WHEN EXISTS (SELECT 1 FROM {Table(key.TargetPath)} AS t WHERE {matches}) THEN 1 ELSE 0 END AS matched
                FROM grouped AS g)
            SELECT CAST(COALESCE(SUM(CASE WHEN usable=1 THEN n ELSE 0 END),0) AS bigint),
                   CAST(COALESCE(SUM(CASE WHEN usable=0 THEN n ELSE 0 END),0) AS bigint),
                   {count}(CASE WHEN usable=1 THEN 1 END), {count}(CASE WHEN matched=1 THEN 1 END)
            FROM measured
            HAVING NOT EXISTS (SELECT 1 FROM {Table(key.TargetPath)} AS t GROUP BY {targetColumns} HAVING {count}(*) > 1)
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var rows = r.GetInt64(0);
        var distinct = r.GetInt64(2);
        return distinct == 0 ? null : new CompositeLink(path, key.TargetPath, key.Columns, rows, r.GetInt64(1), distinct,
            r.GetInt64(3), rows == distinct) { DeclaredConstraint = key.Name };
    }
}
