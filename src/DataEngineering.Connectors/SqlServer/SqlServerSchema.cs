using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

public sealed partial class SqlServerConnector : ICompositeEvidenceSource
{
    // Executed only for full profiles of two selected objects with a declared, enabled and trusted constraint.
    public async Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct)
    {
        if (key.Disabled || key.Untrusted || key.Columns.Count < 2) return null;
        static string Table(string path)
        {
            var (schema, name) = ConnectorExtensions.SplitObjectPath(path);
            return SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(name);
        }
        var sourceColumns = key.Columns.Select(k => "s." + SqlServerTypes.Quote(k.Source)).ToArray();
        var groups = string.Join(", ", sourceColumns);
        var targetColumns = string.Join(", ", key.Columns.Select(k => "t." + SqlServerTypes.Quote(k.Target)));
        var projections = string.Join(", ", sourceColumns.Select((k, i) => $"{k} AS k{i}"));
        var nulls = string.Join(" OR ", key.Columns.Select((_, i) => $"g.k{i} IS NULL"));
        var matches = string.Join(" AND ", key.Columns.Select((k, i) => $"t.{SqlServerTypes.Quote(k.Target)} = g.k{i}"));
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        cmd.CommandText = $"""
            WITH grouped AS (SELECT {projections}, COUNT_BIG(*) AS n FROM {Table(path)} AS s GROUP BY {groups}),
            measured AS (SELECT g.n, CASE WHEN {nulls} THEN 0 ELSE 1 END AS usable,
                CASE WHEN EXISTS (SELECT 1 FROM {Table(key.TargetPath)} AS t WHERE {matches}) THEN 1 ELSE 0 END AS matched
                FROM grouped AS g)
            SELECT COALESCE(SUM(CASE WHEN usable=1 THEN n ELSE 0 END),0),
                   COALESCE(SUM(CASE WHEN usable=0 THEN n ELSE 0 END),0),
                   COUNT_BIG(CASE WHEN usable=1 THEN 1 END), COUNT_BIG(CASE WHEN matched=1 THEN 1 END)
            FROM measured
            HAVING NOT EXISTS (SELECT 1 FROM {Table(key.TargetPath)} AS t GROUP BY {targetColumns} HAVING COUNT_BIG(*) > 1)
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var rows = r.GetInt64(0);
        var distinct = r.GetInt64(2);
        return distinct == 0 ? null : new CompositeLink(path, key.TargetPath, key.Columns, rows, r.GetInt64(1), distinct,
            r.GetInt64(3), rows == distinct) { DeclaredConstraint = key.Name };
    }

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct)
    {
        var (schema, table) = ConnectorExtensions.SplitObjectPath(objectPath);
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        cmd.CommandText = """
            SELECT
                (SELECT c.name AS Name, TYPE_NAME(c.user_type_id) AS Type, c.max_length AS MaxLength,
                        c.precision AS Precision, c.scale AS Scale, c.is_nullable AS Nullable
                 FROM sys.columns c WHERE c.object_id=o.object_id ORDER BY c.column_id FOR JSON PATH),
                (SELECT i.name AS Name, i.is_primary_key AS [Primary], i.is_unique AS [Unique],
                        i.is_unique_constraint AS UniqueConstraint, i.is_disabled AS Disabled, i.filter_definition AS Filter,
                        JSON_QUERY((SELECT COL_NAME(ic.object_id,ic.column_id) AS Name, ic.key_ordinal AS Ordinal,
                                           ic.is_included_column AS Included
                                    FROM sys.index_columns ic WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.column_id>0
                                    ORDER BY ic.key_ordinal,ic.index_column_id FOR JSON PATH)) AS Columns
                 FROM sys.indexes i WHERE i.object_id=o.object_id AND i.index_id>0 AND i.is_hypothetical=0
                 ORDER BY i.index_id FOR JSON PATH),
                (SELECT f.name AS Name, CASE WHEN CHARINDEX('.',rs.name)>0 OR CHARINDEX('.',rt.name)>0 THEN QUOTENAME(rs.name)+'.'+QUOTENAME(rt.name) ELSE rs.name+'.'+rt.name END AS TargetPath, f.is_disabled AS Disabled, f.is_not_trusted AS Untrusted,
                        JSON_QUERY((SELECT COL_NAME(k.parent_object_id,k.parent_column_id) AS Source,
                                           COL_NAME(k.referenced_object_id,k.referenced_column_id) AS Target
                                    FROM sys.foreign_key_columns k WHERE k.constraint_object_id=f.object_id
                                    ORDER BY k.constraint_column_id FOR JSON PATH)) AS Columns
                 FROM sys.foreign_keys f JOIN sys.tables rt ON rt.object_id=f.referenced_object_id
                 JOIN sys.schemas rs ON rs.schema_id=rt.schema_id WHERE f.parent_object_id=o.object_id ORDER BY f.object_id FOR JSON PATH)
            FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
            WHERE s.name=@schema AND o.name=@table AND o.type IN ('U','V')
            """;
        cmd.Parameters.Add("@schema", System.Data.SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@table", System.Data.SqlDbType.NVarChar, 128).Value = table;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        List<T> ReadList<T>(int column) => reader.IsDBNull(column) ? [] : JsonSerializer.Deserialize<List<T>>(reader.GetString(column)) ?? [];
        return new(ReadList<DeclaredColumn>(0), ReadList<CatalogIndex>(1), ReadList<CatalogForeignKey>(2));
    }
}
