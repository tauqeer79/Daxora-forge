using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

public sealed partial class MySqlConnector : IDeclaredSchemaSource, ICompositeEvidenceSource
{
    public Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct) =>
        key.Disabled || key.Untrusted ? Task.FromResult<CompositeLink?>(null) :
        CompositeCatalogEvidence.MeasureAsync(context, path, key.TargetPath, key.Columns, key.Name, () => Open(context), Dialect.Quote, CatalogMeasureDialect.MySql, ct);

    public Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context, string source, string target, List<ForeignKeyMember> members, CancellationToken ct, bool includeEmpty = false) =>
        CompositeCatalogEvidence.MeasureAsync(context, source, target, members, null, () => Open(context), Dialect.Quote, CatalogMeasureDialect.MySql, ct, includeEmpty);

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct)
    {
        var (schema, table) = ConnectorExtensions.SplitObjectPath(objectPath);
        await using var db = Open(context);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(1, context.Timeout.TotalSeconds);
        cmd.CommandText = """
            SELECT table_comment FROM information_schema.tables WHERE table_schema=@s AND table_name=@t;
            SELECT column_name,column_type,character_maximum_length,numeric_precision,numeric_scale,is_nullable,column_comment
            FROM information_schema.columns WHERE table_schema=@s AND table_name=@t ORDER BY ordinal_position;
            SELECT i.index_name,i.non_unique,i.column_name,i.seq_in_index,i.sub_part,c.constraint_type
            FROM information_schema.statistics i LEFT JOIN information_schema.table_constraints c
              ON c.table_schema=i.table_schema AND c.table_name=i.table_name AND c.constraint_name=i.index_name
              AND c.constraint_type IN ('PRIMARY KEY','UNIQUE')
            WHERE i.table_schema=@s AND i.table_name=@t ORDER BY i.index_name,i.seq_in_index;
            SELECT constraint_name,referenced_table_schema,referenced_table_name,column_name,referenced_column_name
            FROM information_schema.key_column_usage WHERE table_schema=@s AND table_name=@t AND referenced_table_name IS NOT NULL
            ORDER BY constraint_name,ordinal_position;
            """;
        foreach (var (key, value) in new[] { ("@s", string.IsNullOrEmpty(schema) ? db.Database : schema), ("@t", table) })
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = key;
            parameter.Value = value;
            cmd.Parameters.Add(parameter);
        }
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        string? Optional(int i) => reader.IsDBNull(i) || reader.GetString(i).Length == 0 ? null : reader.GetString(i);
        int Size(int i, int fallback) => reader.IsDBNull(i) ? fallback : (int)Math.Min(int.MaxValue, Convert.ToInt64(reader.GetValue(i)));
        var description = Optional(0);
        var columns = new List<DeclaredColumn>();
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
            columns.Add(new(reader.GetString(0), reader.GetString(1), Size(2, -1), Size(3, 0), Size(4, 0), reader.GetString(5) == "YES") { Description = Optional(6) });
        var indexes = new Dictionary<string, CatalogIndex>(StringComparer.Ordinal);
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var name = reader.GetString(0);
            if (!indexes.TryGetValue(name, out var index))
                indexes.Add(name, index = new(name, name == "PRIMARY", Size(1, 1) == 0, Optional(5) == "UNIQUE", false, null, []));
            // Functional and prefix indexes cannot certify uniqueness of a raw, complete tuple.
            if (reader.IsDBNull(2) || !reader.IsDBNull(4))
                indexes[name] = index = index with { Filter = "Expression or column prefix" };
            index.Columns.Add(new(Optional(2) ?? "(expression)", Size(3, 0), false));
        }
        var links = new Dictionary<string, CatalogForeignKey>(StringComparer.Ordinal);
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var name = reader.GetString(0);
            if (!links.TryGetValue(name, out var key))
                links.Add(name, key = new(name, ConnectorExtensions.JoinObjectPath(reader.GetString(1), reader.GetString(2)), false, false, []));
            key.Columns.Add(new(reader.GetString(3), reader.GetString(4)));
        }
        return new(columns, indexes.Values.ToList(), links.Values.ToList()) { Description = description, ConstraintCoverage=ConstraintCatalogCoverage.VisibleCatalog };
    }
}
