using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

public sealed partial class SqlServerConnector : ICompositeEvidenceSource, IWarehousePublicationSink, IAtomicWarehousePublisher, IWarehouseVersionCatalog
{
    public Task<IReadOnlyList<WarehouseVersionInfo>> VersionsAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct) =>
        Sql.WarehousePublicationStore.VersionsAsync(new SqlConnection(BuildConnectionString(context)), SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), false, model, context.Timeout, ct);

    public Task<WarehouseRetentionPolicy> RetentionAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct) =>
        Sql.WarehousePublicationStore.RetentionAsync(new SqlConnection(BuildConnectionString(context)), schema, false, SqlServerTypes.Quote, model, context.Timeout, ct);

    public Task SetRetentionAsync(ConnectorContext context, string schema, Guid model, WarehouseRetentionPolicy policy, CancellationToken ct) =>
        Sql.WarehousePublicationStore.SetRetentionAsync(new SqlConnection(BuildConnectionString(context)), SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), schema, false, SqlServerTypes.Quote, model, policy, context.Timeout, ct);

    public Task RetireAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct) =>
        Sql.WarehousePublicationStore.RetireAsync(new SqlConnection(BuildConnectionString(context)), SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), schema, false, SqlServerTypes.Quote, model, target, expectedActive, context.Timeout, ct);

    public Task RestoreAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct) =>
        Sql.WarehousePublicationStore.RestoreAsync(new SqlConnection(BuildConnectionString(context)), SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), schema, false, SqlServerTypes.Quote, model, target, expectedActive, context.Timeout, ct);

    public Task<PublishedWarehouse> ActivateAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct) =>
        Sql.WarehousePublicationStore.SaveAsync(new SqlConnection(BuildConnectionString(context)),
            SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), false,
            publication, context.Timeout, ct, schema, SqlServerTypes.Quote);

    public Task<PublishedWarehouse> StorePublicationAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct) =>
        Sql.WarehousePublicationStore.SaveAsync(new SqlConnection(BuildConnectionString(context)),
            SqlServerTypes.Quote(schema) + "." + SqlServerTypes.Quote(Sql.WarehousePublicationStore.TableName), false, publication, context.Timeout, ct);
    // Executed only for full profiles of two selected objects with a declared, enabled and trusted constraint.
    public async Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct)
    {
        if (key.Disabled || key.Untrusted) return null;
        return await DataEngineering.Connectors.Sql.CompositeCatalogEvidence.MeasureAsync(context, path, key.TargetPath, key.Columns, key.Name, () => new SqlConnection(BuildConnectionString(context)), SqlServerTypes.Quote, DataEngineering.Connectors.Sql.CatalogMeasureDialect.SqlServer, ct);
    }

    public Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context, string source, string target, List<ForeignKeyMember> members, CancellationToken ct, bool includeEmpty = false) =>
        DataEngineering.Connectors.Sql.CompositeCatalogEvidence.MeasureAsync(context,source,target,members,null,() => new SqlConnection(BuildConnectionString(context)),SqlServerTypes.Quote,DataEngineering.Connectors.Sql.CatalogMeasureDialect.SqlServer,ct, includeEmpty);

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct)
    {
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        return await ReadPhysicalCatalogAsync(db, objectPath, context.Timeout, false, ct);
    }

    // Share the same native key order, trust flags and descriptions with SQL Server reached through ODBC.
    internal static async Task<DeclaredSchema?> ReadPhysicalCatalogAsync(System.Data.Common.DbConnection db,
        string objectPath, TimeSpan timeout, bool positionalParameters, CancellationToken ct)
    {
        var (schema, table) = ConnectorExtensions.SplitObjectPath(objectPath);
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, timeout.TotalSeconds);
        cmd.CommandText = """
            SELECT
                (SELECT c.name AS Name, TYPE_NAME(c.user_type_id) AS Type, CASE WHEN c.max_length > 0 AND TYPE_NAME(c.system_type_id) IN ('nchar','nvarchar')
                             THEN c.max_length / 2 ELSE c.max_length END AS MaxLength,
                        c.precision AS Precision, c.scale AS Scale, c.is_nullable AS Nullable,
                        (SELECT CONVERT(nvarchar(4000),ep.value) FROM sys.extended_properties ep WHERE ep.class=1 AND ep.major_id=c.object_id AND ep.minor_id=c.column_id AND ep.name=N'MS_Description') AS Description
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
                ,(SELECT CONVERT(nvarchar(4000),ep.value) FROM sys.extended_properties ep WHERE ep.class=1 AND ep.major_id=o.object_id AND ep.minor_id=0 AND ep.name=N'MS_Description')
            FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
            WHERE s.name=@schema AND o.name=@table AND o.type IN ('U','V')
            """;
        if (positionalParameters) cmd.CommandText = cmd.CommandText.Replace("@schema", "?").Replace("@table", "?");
        foreach (var (name, value) in new[] { ("@schema", schema), ("@table", table) })
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = name;
            parameter.DbType = System.Data.DbType.String;
            parameter.Size = 128;
            parameter.Value = value;
            cmd.Parameters.Add(parameter);
        }
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        List<T> ReadList<T>(int column) => reader.IsDBNull(column) ? [] : JsonSerializer.Deserialize<List<T>>(reader.GetString(column)) ?? [];
        return new(ReadList<DeclaredColumn>(0), ReadList<CatalogIndex>(1), ReadList<CatalogForeignKey>(2)) { Description=reader.IsDBNull(3)?null:reader.GetString(3), ConstraintCoverage=ConstraintCatalogCoverage.VisibleCatalog };
    }
}
