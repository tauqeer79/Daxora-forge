using System.Data.Common;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal enum CatalogMeasureDialect { PostgreSql, SqlServer, MySql, Oracle }

internal static class CompositeCatalogEvidence
{
    internal static async Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, string targetPath, List<ForeignKeyMember> members, string? declaration, Func<DbConnection> open, Func<string,string> quote, CatalogMeasureDialect dialect, CancellationToken ct, bool includeEmpty = false)
    {
        await using var db = open();
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        return await MeasureAsync(cmd, path, targetPath, members, declaration, quote, dialect, ct, includeEmpty);
    }

    internal static async Task<CompositeLink?> MeasureAsync(DbCommand cmd, string path, string targetPath,
        List<ForeignKeyMember> members, string? declaration, Func<string,string> quote, CatalogMeasureDialect dialect,
        CancellationToken ct, bool includeEmpty)
    {
        var integer = dialect switch { CatalogMeasureDialect.MySql => "SIGNED", CatalogMeasureDialect.Oracle => "NUMBER(19)", _ => "bigint" };
        var count = dialect == CatalogMeasureDialect.SqlServer ? "COUNT_BIG" : "COUNT";
        if (members.Count == 0) return null;
        string Table(string path)
        {
            var (schema, name) = ConnectorExtensions.SplitObjectPath(path);
            return string.IsNullOrEmpty(schema) ? quote(name) : quote(schema) + "." + quote(name);
        }
        var sourceColumns = members.Select(k => "s." + quote(k.Source)).ToArray();
        var groups = string.Join(", ", sourceColumns);
        var targetColumns = string.Join(", ", members.Select(k => "t." + quote(k.Target)));
        var projections = string.Join(", ", sourceColumns.Select((k, i) => $"{k} AS k{i}"));
        var nulls = string.Join(" OR ", members.Select((_, i) => $"g.k{i} IS NULL"));
        var matches = string.Join(" AND ", members.Select((k, i) => $"t.{quote(k.Target)} = g.k{i}"));
        cmd.CommandText = $"""
            WITH grouped AS (SELECT {projections}, {count}(*) AS n FROM {Table(path)} s GROUP BY {groups}),
            measured AS (SELECT g.n, CASE WHEN {nulls} THEN 0 ELSE 1 END AS usable,
                CASE WHEN EXISTS (SELECT 1 FROM {Table(targetPath)} t WHERE {matches}) THEN 1 ELSE 0 END AS matched
                FROM grouped g)
            SELECT CAST(COALESCE(SUM(CASE WHEN usable=1 THEN n ELSE 0 END),0) AS {integer}),
                   CAST(COALESCE(SUM(CASE WHEN usable=0 THEN n ELSE 0 END),0) AS {integer}),
                   {count}(CASE WHEN usable=1 THEN 1 END), {count}(CASE WHEN matched=1 THEN 1 END),
                   CAST(COALESCE(SUM(CASE WHEN usable=1 AND matched=0 THEN n ELSE 0 END),0) AS {integer})
            FROM measured
            HAVING NOT EXISTS (SELECT 1 FROM {Table(targetPath)} t GROUP BY {targetColumns} HAVING {count}(*) > 1)
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var rows = r.GetInt64(0);
        var distinct = r.GetInt64(2);
        return distinct == 0 && !includeEmpty ? null : new CompositeLink(path, targetPath, members, rows, r.GetInt64(1), distinct,
            r.GetInt64(3), rows > 0 && rows == distinct) { DeclaredConstraint = declaration, OrphanRows = r.GetInt64(4) };
    }
}
