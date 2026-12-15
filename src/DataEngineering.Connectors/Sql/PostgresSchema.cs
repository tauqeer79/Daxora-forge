using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

public sealed partial class PostgresConnector : ICompositeEvidenceSource, IWarehousePublicationSink, IAtomicWarehousePublisher, IWarehouseVersionCatalog
{
    public Task<IReadOnlyList<WarehouseVersionInfo>> VersionsAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct) =>
        WarehousePublicationStore.VersionsAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), true, model, context.Timeout, ct);

    public Task<WarehouseRetentionPolicy> RetentionAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct) =>
        WarehousePublicationStore.RetentionAsync(Open(context), schema, true, Dialect.Quote, model, context.Timeout, ct);

    public Task SetRetentionAsync(ConnectorContext context, string schema, Guid model, WarehouseRetentionPolicy policy, CancellationToken ct) =>
        WarehousePublicationStore.SetRetentionAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), schema, true, Dialect.Quote, model, policy, context.Timeout, ct);

    public Task RetireAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct) =>
        WarehousePublicationStore.RetireAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), schema, true, Dialect.Quote, model, target, expectedActive, context.Timeout, ct);

    public Task RestoreAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct) =>
        WarehousePublicationStore.RestoreAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), schema, true, Dialect.Quote, model, target, expectedActive, context.Timeout, ct);

    public Task<PublishedWarehouse> ActivateAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct) =>
        WarehousePublicationStore.SaveAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), true,
            publication, context.Timeout, ct, schema, Dialect.Quote,
            reuseVerifiedSnapshots: context.Get("warehouseSnapshotStorage") == "Reuse verified snapshots");

    public Task<PublishedWarehouse> StorePublicationAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct) =>
        WarehousePublicationStore.SaveAsync(Open(context), Dialect.Table(schema, WarehousePublicationStore.TableName), true, publication, context.Timeout, ct);
    public Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct) =>
        key.Disabled || key.Untrusted ? Task.FromResult<CompositeLink?>(null) :
        CompositeCatalogEvidence.MeasureAsync(context, path, key.TargetPath, key.Columns, key.Name, () => Open(context), Dialect.Quote, CatalogMeasureDialect.PostgreSql, ct);

    public Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context, string source, string target, List<ForeignKeyMember> members, CancellationToken ct, bool includeEmpty = false) =>
        CompositeCatalogEvidence.MeasureAsync(context, source, target, members, null, () => Open(context), Dialect.Quote, CatalogMeasureDialect.PostgreSql, ct, includeEmpty);

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct)
    {
        var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath);
        await using var db = Open(context);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(1, context.Timeout.TotalSeconds);
        cmd.CommandText = """
            SELECT obj_description(t.oid,'pg_class'),
              (SELECT json_agg(json_build_object('Name',a.attname,'Type',format_type(a.atttypid,a.atttypmod),
                 'MaxLength',coalesce(c.character_maximum_length,-1),'Precision',coalesce(c.numeric_precision,0),
                 'Scale',coalesce(c.numeric_scale,0),'Nullable',NOT a.attnotnull,'Description',col_description(t.oid,a.attnum))
                 ORDER BY a.attnum)::text FROM pg_attribute a
                 LEFT JOIN information_schema.columns c ON c.table_schema=n.nspname AND c.table_name=t.relname AND c.column_name=a.attname
                 WHERE a.attrelid=t.oid AND a.attnum>0 AND NOT a.attisdropped),
              (SELECT json_agg(json_build_object('Name',idx.relname,'Primary',i.indisprimary,'Unique',i.indisunique,
                 'UniqueConstraint',EXISTS(SELECT 1 FROM pg_constraint u WHERE u.conindid=i.indexrelid AND u.contype='u'),
                 'Disabled',NOT i.indisvalid,'Filter',pg_get_expr(i.indpred,i.indrelid),
                 'Columns',(SELECT json_agg(json_build_object('Name',coalesce(att.attname,pg_get_indexdef(i.indexrelid,k.pos::int,true)),
                    'Ordinal',k.pos,'Included',k.pos>i.indnkeyatts) ORDER BY k.pos)
                    FROM unnest(i.indkey) WITH ORDINALITY k(num,pos)
                    LEFT JOIN pg_attribute att ON att.attrelid=t.oid AND att.attnum=k.num)) ORDER BY idx.relname)::text
                 FROM pg_index i JOIN pg_class idx ON idx.oid=i.indexrelid WHERE i.indrelid=t.oid),
              (SELECT json_agg(json_build_object('Name',f.conname,'TargetSchema',ns.nspname,'TargetTable',rt.relname,
                 'Disabled',NOT COALESCE((to_jsonb(f)->>'conenforced')::boolean,true),
                 'Untrusted',NOT f.convalidated,'Columns',(SELECT json_agg(json_build_object('Source',sa.attname,'Target',ta.attname) ORDER BY k.pos)
                    FROM unnest(f.conkey,f.confkey) WITH ORDINALITY k(snum,tnum,pos)
                    JOIN pg_attribute sa ON sa.attrelid=t.oid AND sa.attnum=k.snum
                    JOIN pg_attribute ta ON ta.attrelid=rt.oid AND ta.attnum=k.tnum)) ORDER BY f.conname)::text
                 FROM pg_constraint f JOIN pg_class rt ON rt.oid=f.confrelid JOIN pg_namespace ns ON ns.oid=rt.relnamespace
                 WHERE f.conrelid=t.oid AND f.contype='f')
            FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
            WHERE n.nspname=@schema AND t.relname=@name AND t.relkind IN ('r','v','p','m','f')
            """;
        foreach (var (key, value) in new[] { ("schema", string.IsNullOrEmpty(schema) ? "public" : schema), ("name", name) })
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = key;
            parameter.Value = value;
            cmd.Parameters.Add(parameter);
        }
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        List<T> Read<T>(int i) => reader.IsDBNull(i) ? [] : JsonSerializer.Deserialize<List<T>>(reader.GetString(i)) ?? [];
        return new(Read<DeclaredColumn>(1), Read<CatalogIndex>(2), Read<PostgresReference>(3).Select(f =>
            new CatalogForeignKey(f.Name, ConnectorExtensions.JoinObjectPath(f.TargetSchema,f.TargetTable),f.Disabled,f.Untrusted,f.Columns)).ToList())
            { ConstraintCoverage=ConstraintCatalogCoverage.VisibleCatalog, Description = reader.IsDBNull(0) ? null : reader.GetString(0) };
    }
    private sealed record PostgresReference(string Name, string TargetSchema, string TargetTable, bool Disabled, bool Untrusted, List<ForeignKeyMember> Columns);
}
