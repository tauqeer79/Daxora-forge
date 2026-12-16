using System.Data;
using System.Data.Common;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static class OdbcCatalog
{
    internal static async Task<bool> IsSqlServerAsync(DbConnection connection, CancellationToken ct)
    {
        try
        {
            var info = await connection.GetSchemaAsync(DbMetaDataCollectionNames.DataSourceInformation, ct);
            return info.Columns.Contains("DataSourceProductName") && info.Rows.Count == 1 &&
                string.Equals(Convert.ToString(info.Rows[0]["DataSourceProductName"]), "Microsoft SQL Server", StringComparison.OrdinalIgnoreCase);
        }
        catch (NotSupportedException) { return false; }
        catch (System.Data.Odbc.OdbcException ex) when (ex.Errors.Cast<System.Data.Odbc.OdbcError>().Any(e => e.SQLState is "IM001" or "HYC00"))
        { return false; }
    }
    internal static async Task<DeclaredSchema?> ReadAsync(DbConnection db, string path, CancellationToken ct, TimeSpan? nativeTimeout = null)
    {
        await using (db)
        {
            var (schema,name) = ConnectorExtensions.SplitObjectPath(path);
            await db.OpenAsync(ct);
            if (nativeTimeout is { } timeout && await IsSqlServerAsync(db, ct))
                return await SqlServer.SqlServerConnector.ReadPhysicalCatalogAsync(db, path, timeout, true, ct);
            var supported=await db.GetSchemaAsync(DbMetaDataCollectionNames.MetaDataCollections,ct);
            var collections=supported.Rows.Cast<DataRow>().ToDictionary(r=>Convert.ToString(r["CollectionName"])!,
                r=>Convert.ToInt32(r["NumberOfRestrictions"]),StringComparer.OrdinalIgnoreCase);
            async Task<DataTable?> Read(string collection)
            {
                if (!collections.TryGetValue(collection,out var count) || count < 3) return null;
                var restrictions=new string?[count];
                restrictions[0]=string.IsNullOrWhiteSpace(db.Database) ? null : db.Database;
                restrictions[1]=schema;
                restrictions[2]=name;
                try { return await db.GetSchemaAsync(collection,restrictions,ct); }
                catch (NotSupportedException) { return null; }
                catch (System.Data.Odbc.OdbcException ex) when(ex.Errors.Cast<System.Data.Odbc.OdbcError>().Any(e=>e.SQLState is "IM001" or "HYC00"))
                { return null; }
            }
            static string? Text(DataRow row,string field) => row.Table.Columns.Contains(field) && !row.IsNull(field)
                ? Convert.ToString(row[field]) : null;
            static int Number(DataRow row,string field,int fallback=0) => long.TryParse(Text(row,field),out var n)
                ? (int)Math.Clamp(n,int.MinValue,int.MaxValue) : fallback;
            var metadata=await Read("Columns");
            if (metadata is null || metadata.Rows.Count==0) return null;
            var columns = metadata.Rows.Cast<DataRow>().OrderBy(r=>Number(r,"ORDINAL_POSITION")).Select(r=>
                new DeclaredColumn(Text(r,"COLUMN_NAME")!, Text(r,"TYPE_NAME") ?? "",
                    Number(r,"CHAR_OCTET_LENGTH",-1),Number(r,"COLUMN_SIZE"),Number(r,"DECIMAL_DIGITS"),
                    Number(r,"NULLABLE",2)!=0) { Description=Text(r,"REMARKS") }).ToList();
            var indexes = new List<CatalogIndex>();
            if(await Read("Indexes") is { } keys && keys.Columns.Contains("INDEX_NAME") && keys.Columns.Contains("COLUMN_NAME"))
            {
                foreach(var index in keys.Rows.Cast<DataRow>().Where(r=>Text(r,"INDEX_NAME")!=null && Text(r,"COLUMN_NAME")!=null)
                    .GroupBy(r=>Text(r,"INDEX_NAME")!))
                {
                    var first=index.First();
                    var unique=Text(first,"NON_UNIQUE") is "0" or "False";
                    indexes.Add(new(index.Key,false,unique,false,false,Text(first,"FILTER_CONDITION") ?? "Driver-reported index",
                        index.OrderBy(r=>Number(r,"ORDINAL_POSITION")).Select(r=>new IndexMember(Text(r,"COLUMN_NAME")!,Number(r,"ORDINAL_POSITION"),false)).ToList()));
                }
            }
            // SQLStatistics does not identify primary-key constraints or ordered foreign-key pairs.
            return new(columns,indexes,[]) { ConstraintCoverage=ConstraintCatalogCoverage.Unavailable };
        }
    }
}

public sealed partial class OdbcConnector : IDeclaredSchemaSource, ICompositeEvidenceSource
{
    public Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct) =>
        OdbcCatalog.ReadAsync(Open(context), objectPath, ct, context.Timeout);

    public Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct) =>
        key.Disabled || key.Untrusted ? Task.FromResult<CompositeLink?>(null) :
        MeasureNativeTupleAsync(context, path, key.TargetPath, key.Columns, key.Name, false, ct);

    public Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context, string source, string target,
        List<ForeignKeyMember> members, CancellationToken ct, bool includeEmpty = false) =>
        MeasureNativeTupleAsync(context, source, target, members, null, includeEmpty, ct);

    private async Task<CompositeLink?> MeasureNativeTupleAsync(ConnectorContext context, string source, string target,
        List<ForeignKeyMember> members, string? declaration, bool includeEmpty, CancellationToken ct)
    {
        await using var db = Open(context);
        await db.OpenAsync(ct);
        if (!await OdbcCatalog.IsSqlServerAsync(db, ct)) return null;
        await using var cmd = db.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        return await CompositeCatalogEvidence.MeasureAsync(cmd, source, target, members, declaration,
            SqlServer.SqlServerTypes.Quote, CatalogMeasureDialect.SqlServer, ct, includeEmpty);
    }
}

public sealed partial class SnowflakeConnector : IDeclaredSchemaSource
{
    public Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context,string objectPath,CancellationToken ct) =>
        OdbcCatalog.ReadAsync(Open(context),objectPath,ct);
}
