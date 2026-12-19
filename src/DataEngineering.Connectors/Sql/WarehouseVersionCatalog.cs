using System.Data.Common;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    private static void SetParameter(DbCommand cmd, string name, object value)
    {
        var par = cmd.CreateParameter();
        par.ParameterName = name;
        par.Value = value;
        cmd.Parameters.Add(par);
    }

    private static async Task EnsureRollbackColumnAsync(DbCommand cmd, string catalog, bool postgres, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        if (!postgres) SetParameter(cmd, "objectName", catalog);
        cmd.CommandText = postgres ? $"ALTER TABLE {catalog} ADD COLUMN IF NOT EXISTS last_rollback_at timestamptz NULL"
            : $"IF COL_LENGTH(@objectName,'last_rollback_at') IS NULL ALTER TABLE {catalog} ADD last_rollback_at datetimeoffset NULL";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
    }

    internal static async Task<IReadOnlyList<WarehouseVersionInfo>> VersionsAsync(DbConnection db, string catalog,
        bool postgres, Guid model, TimeSpan timeout, CancellationToken ct)
    {
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(1, timeout.TotalSeconds);
        SetParameter(cmd, "model", model);
        // Project only receipt summaries. Size is allocated snapshot storage (including indexes), excluding staging and catalog storage.
        cmd.CommandText = postgres ? $"""
            SELECT v.publication_id, v.validated_at, v.is_active, COALESCE(t.rows,0)::bigint, t.tables,
              COALESCE((SELECT SUM(pg_total_relation_size(c.oid)) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname=v.manifest->>'releaseSchema' AND c.relkind IN ('r','m')),0)::bigint,
              EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspname=v.manifest->>'releaseSchema'), v.manifest->>'sharedSnapshotSchema'
            FROM {catalog} v CROSS JOIN LATERAL (
              SELECT SUM((e->>'rowsWritten')::bigint) AS rows, COUNT(*)::int AS tables FROM jsonb_array_elements(v.manifest->'tables') e
            ) t WHERE v.model_id=@model ORDER BY v.is_active DESC,v.validated_at DESC
            """ : $"""
            SELECT v.publication_id,v.validated_at,v.is_active,COALESCE(t.nrows,0),t.ntables,COALESCE(s.bytes,0),
              CAST(CASE WHEN SCHEMA_ID(JSON_VALUE(v.manifest,'$.releaseSchema')) IS NOT NULL THEN 1 ELSE 0 END AS bit), CAST(NULL AS nvarchar(128))
            FROM {catalog} v CROSS APPLY (
              SELECT SUM(rowsWritten) nrows,COUNT(*) ntables FROM OPENJSON(v.manifest,'$.tables') WITH(rowsWritten bigint '$.rowsWritten')
            ) t OUTER APPLY (
              SELECT SUM(CAST(a.total_pages AS bigint))*8192 bytes FROM sys.tables st JOIN sys.schemas ns ON ns.schema_id=st.schema_id
              JOIN sys.partitions p ON p.object_id=st.object_id
              JOIN sys.allocation_units a ON (a.type IN (1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
              WHERE ns.name=JSON_VALUE(v.manifest,'$.releaseSchema')
            ) s WHERE v.model_id=@model ORDER BY v.is_active DESC,v.validated_at DESC
            """;
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        var result = new List<WarehouseVersionInfo>();
        while (await rows.ReadAsync(ct))
        {
            var at = rows.GetValue(1) switch { DateTime d => new DateTimeOffset(d.ToUniversalTime()), DateTimeOffset d => d, _ => throw new InvalidDataException("Invalid validation time.") };
            result.Add(new(rows.GetGuid(0), at, rows.GetBoolean(2), rows.GetInt64(3), rows.GetInt32(4), rows.GetInt64(5), rows.GetBoolean(6))
            { SharedSnapshotSchema = rows.IsDBNull(7) ? null : rows.GetString(7) });
        }
        return result;
    }

    internal static async Task RestoreAsync(DbConnection db, string catalog, string schema, bool postgres,
        Func<string,string> quote, Guid model, Guid target, Guid expectedActive, TimeSpan timeout, CancellationToken ct)
    {
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1, timeout.TotalSeconds);
        await LockPublicationAsync(cmd, catalog, postgres, ct);
        await EnsureRollbackColumnAsync(cmd, catalog, postgres, ct);
        SetParameter(cmd, "model", model);
        SetParameter(cmd, "expected", expectedActive);
        SetParameter(cmd, "target", target);
        var active = postgres ? "true" : "1";
        cmd.CommandText = $"SELECT {(postgres ? "manifest::text" : "manifest")} FROM {catalog} WHERE model_id=@model AND publication_id=@expected AND is_active={active}";
        var current = await cmd.ExecuteScalarAsync(ct) as string;
        if (current is null) throw new WarehouseVersionConflict("The active warehouse changed. Reload its history.");
        cmd.CommandText = $"SELECT {(postgres ? "manifest::text" : "manifest")} FROM {catalog} WHERE model_id=@model AND publication_id=@target";
        var saved = await cmd.ExecuteScalarAsync(ct) as string;
        if (saved is null) throw new WarehouseVersionConflict("That warehouse version is unavailable.");
        var receipt = JsonSerializer.Deserialize<PublishedWarehouse>(saved, Json)!;
        var live = JsonSerializer.Deserialize<PublishedWarehouse>(current, Json)!;
        if (receipt.ReleaseSchema != "dx_release_" + target.ToString("N") ||
            !receipt.Tables.Select(t => t.DestinationTable).ToHashSet(StringComparer.Ordinal).SetEquals(live.Tables.Select(t => t.DestinationTable)) ||
            receipt.Tables.Any(t => t.DestinationSchema != schema))
            throw new WarehouseVersionConflict("Rollback requires a managed immutable snapshot with the same set of published tables.");
        cmd.Parameters.Clear();
        SetParameter(cmd, "release", receipt.ReleaseSchema);
        cmd.CommandText = postgres ? "SELECT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname=@release)" : "SELECT IIF(SCHEMA_ID(@release) IS NULL,0,1)";
        if (!Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct))) throw new WarehouseVersionConflict("The retained snapshot has been retired.");
        if (target == expectedActive) { await tx.CommitAsync(ct); return; }
        cmd.Parameters.Clear();
        var tables = receipt.Tables.OrderBy(t => t.DestinationTable, StringComparer.Ordinal).ToList();
        foreach (var t in tables)
        {
            var name = quote(t.DestinationTable);
            var serving = quote(schema) + "." + name;
            var physical = quote(receipt.ReleaseSchema) + "." + name;
            cmd.CommandText = postgres ? $"SELECT COUNT(*) FROM {physical}" : $"SELECT COUNT_BIG(*) FROM {physical} WITH (TABLOCK,HOLDLOCK)";
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) != t.RowsWritten)
                throw new WarehouseVersionConflict($"The retained snapshot row count changed for {t.DestinationTable}.");
            var currentColumns=await ColumnsAsync(cmd, serving, ct);
            var retainedColumns=await ColumnsAsync(cmd, physical, ct);
            if (currentColumns.Count!=retainedColumns.Count || currentColumns.Except(retainedColumns).Any())
                throw new WarehouseVersionConflict($"Rollback would change the published columns of {t.DestinationTable}.");
            var projection=string.Join(", ",currentColumns.Select(c=>quote(c.Name!)));
            cmd.CommandText = postgres ? $"CREATE OR REPLACE VIEW {serving} AS SELECT {projection} FROM {physical}"
                : $"ALTER VIEW {serving} AS SELECT {projection} FROM {physical} UNION ALL SELECT {projection} FROM {physical} WHERE 1=0";
            if(postgres && t.BasePartitions>0 && t.PatchDepth==0)
                cmd.CommandText+=$" UNION ALL SELECT {projection} FROM {physical} WHERE FALSE";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        SetParameter(cmd, "expected", expectedActive);
        SetParameter(cmd, "target", target);
        SetParameter(cmd, "now", DateTimeOffset.UtcNow);
        cmd.CommandText = $"UPDATE {catalog} SET is_active={(postgres ? "false" : "0")} WHERE publication_id=@expected";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.CommandText = $"UPDATE {catalog} SET is_active={active}, last_rollback_at=@now WHERE publication_id=@target";
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }
}
