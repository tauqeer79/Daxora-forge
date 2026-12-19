using System.Data.Common;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    private static async Task LockPublicationAsync(DbCommand cmd, string table, bool postgres, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        SetParameter(cmd, "resource", "Daxora.WarehousePublication." + table);
        cmd.CommandText = postgres ? "SELECT pg_advisory_xact_lock(hashtext(@resource))" : """
            DECLARE @rc int;
            EXEC @rc=sys.sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=30000;
            IF @rc < 0 THROW 51000,'Unable to acquire warehouse publication lock.',1;
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
    }

    private static async Task<WarehouseRetentionPolicy> ReadPolicyAsync(DbCommand cmd, string table, bool postgres, Guid model, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        SetParameter(cmd, "path", table);
        cmd.CommandText = postgres ? "SELECT to_regclass(@path) IS NOT NULL" : "SELECT IIF(OBJECT_ID(@path,'U') IS NULL,0,1)";
        if (!Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct))) return new();
        cmd.Parameters.Clear();
        SetParameter(cmd, "model", model);
        cmd.CommandText = $"SELECT enabled, keep_versions, age_days FROM {table} WHERE model_id=@model";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new(reader.GetBoolean(0),reader.GetInt32(1),reader.GetInt32(2)) : new();
    }

    internal static async Task<WarehouseRetentionPolicy> RetentionAsync(DbConnection db, string schema, bool postgres, Func<string,string> quote,
        Guid model, TimeSpan timeout, CancellationToken ct)
    {
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = (int)Math.Max(1,timeout.TotalSeconds);
        return await ReadPolicyAsync(cmd, quote(schema)+"."+quote("daxora_warehouse_retention_v1"), postgres, model, ct);
    }

    internal static async Task SetRetentionAsync(DbConnection db, string catalog, string schema, bool postgres, Func<string,string> quote,
        Guid model, WarehouseRetentionPolicy policy, TimeSpan timeout, CancellationToken ct)
    {
        if (policy.KeepVersions is < 2 or > 10000 || policy.MinimumAgeDays is < 0 or > 36500)
            throw new WarehouseVersionConflict("Retention requires 2 to 10,000 retained versions and an age between 0 and 36,500 days.");
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1,timeout.TotalSeconds);
        await LockPublicationAsync(cmd, catalog, postgres, ct);
        var table = quote(schema)+"."+quote("daxora_warehouse_retention_v1");
        if (!postgres) SetParameter(cmd, "path", table);
        cmd.CommandText = postgres ? $"CREATE TABLE IF NOT EXISTS {table} (model_id uuid PRIMARY KEY, enabled boolean NOT NULL,keep_versions int NOT NULL,age_days int NOT NULL)"
            : $"IF OBJECT_ID(@path,'U') IS NULL CREATE TABLE {table} (model_id uniqueidentifier PRIMARY KEY,enabled bit NOT NULL,keep_versions int NOT NULL,age_days int NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
        SetParameter(cmd,"model",model);
        SetParameter(cmd,"enabled",policy.Enabled);
        SetParameter(cmd,"keep",policy.KeepVersions);
        SetParameter(cmd,"age",policy.MinimumAgeDays);
        cmd.CommandText = $"DELETE FROM {table} WHERE model_id=@model";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.CommandText = $"INSERT INTO {table}(model_id,enabled,keep_versions,age_days) VALUES(@model,@enabled,@keep,@age)";
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    internal static async Task RetireAsync(DbConnection db, string catalog, string schema, bool postgres, Func<string,string> quote,
        Guid model, Guid target, Guid expectedActive, TimeSpan timeout, CancellationToken ct)
    {
        if (target == expectedActive) throw new WarehouseVersionConflict("The active publication is protected.");
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1, timeout.TotalSeconds);
        await LockPublicationAsync(cmd, catalog, postgres, ct);
        var policy = await ReadPolicyAsync(cmd, quote(schema)+"."+quote("daxora_warehouse_retention_v1"), postgres, model, ct);
        if (!policy.Enabled) throw new WarehouseVersionConflict("Warehouse retention cleanup is disabled.");
        cmd.Parameters.Clear();
        SetParameter(cmd, "model", model);
        SetParameter(cmd, "expected", expectedActive);
        cmd.CommandText = $"SELECT COUNT(*) FROM {catalog} WHERE model_id=@model AND publication_id=@expected AND is_active={(postgres?"true":"1")}";
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) != 1) throw new WarehouseVersionConflict("The active warehouse changed. Reload its history.");
        cmd.Parameters.Clear();
        SetParameter(cmd,"model",model);
        SetParameter(cmd,"target",target);
        SetParameter(cmd,"keep",policy.KeepVersions);
        SetParameter(cmd,"cutoff",DateTimeOffset.UtcNow.AddDays(-policy.MinimumAgeDays));
        var retained = postgres ? "EXISTS(SELECT 1 FROM pg_namespace n WHERE n.nspname=v.manifest->>'releaseSchema')" : "SCHEMA_ID(JSON_VALUE(v.manifest,'$.releaseSchema')) IS NOT NULL";
        cmd.CommandText = $"""
            WITH retained AS (SELECT v.*, ROW_NUMBER() OVER(ORDER BY is_active DESC, validated_at DESC, publication_id DESC) AS position
              FROM {catalog} v WHERE model_id=@model AND {retained})
            SELECT {(postgres?"manifest::text":"manifest")} FROM retained WHERE publication_id=@target AND position>@keep AND validated_at<=@cutoff
            """;
        var json = await cmd.ExecuteScalarAsync(ct) as string;
        if (json is null) throw new WarehouseVersionConflict("The selected version is protected by retention, or is unavailable.");
        var receipt = JsonSerializer.Deserialize<PublishedWarehouse>(json, Json)!;
        var release = "dx_release_" + target.ToString("N");
        if (receipt.ReleaseSchema != release || receipt.ModelId != model || receipt.Tables.Count == 0 || receipt.Tables.Any(t=>t.DestinationSchema!=schema))
            throw new WarehouseVersionConflict("Only verified managed snapshots can be retired.");
        cmd.Parameters.Clear();
        if (!postgres)
        {
            // READ COMMITTED releases row locks between statements. Also protect outstanding SQL
            // Server reader transactions, including snapshot readers, before attempting nonblocking DDL.
            cmd.CommandText = """
                SELECT IIF(IS_SRVROLEMEMBER('sysadmin')=1 OR HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER STATE')=1
                   OR HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER PERFORMANCE STATE')=1,1,0)
                """;
            if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) != 1)
                throw new WarehouseVersionConflict("Cleanup needs permission to verify outstanding SQL Server reader transactions.");
            cmd.CommandText = """
                SELECT COUNT(*) FROM sys.dm_tran_session_transactions st JOIN sys.dm_tran_database_transactions dt ON dt.transaction_id=st.transaction_id
                JOIN sys.dm_exec_sessions sessions ON sessions.session_id=st.session_id
                WHERE dt.database_id=DB_ID() AND sessions.is_user_process=1 AND st.session_id<>@@SPID
                """;
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) != 0)
                throw new WarehouseVersionConflict("Cleanup must wait for other transactions using this database.");
            SetParameter(cmd,"release",release);
            cmd.CommandText = """
                SELECT (SELECT COUNT(*) FROM sys.sql_expression_dependencies d WHERE d.referenced_schema_name=@release
                          OR OBJECT_SCHEMA_NAME(d.referenced_id)=@release)
                     + (SELECT COUNT(*) FROM sys.synonyms WHERE PARSENAME(base_object_name,2)=@release)
                """;
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) != 0)
                throw new WarehouseVersionConflict("Another database object depends on the retained snapshot.");
            cmd.Parameters.Clear();
        }
        // Nonblocking DDL leaves an in-use snapshot intact. No CASCADE; unexpected dependencies or
        // objects abort the transaction. The staging data and historical manifest remain available.
        cmd.CommandText = postgres ? "SET LOCAL lock_timeout='100ms'" : "SET LOCK_TIMEOUT 100";
        await cmd.ExecuteNonQueryAsync(ct);
        try
        {
            foreach (var t in receipt.Tables.OrderBy(t=>t.DestinationTable,StringComparer.Ordinal))
            {
                var objectType = postgres ? (receipt.SharedSnapshotSchema is null && t.PatchDepth==0 ? (t.BasePartitions>0 ? "TABLE" : "MATERIALIZED VIEW") : "VIEW") : "TABLE";
                cmd.CommandText = $"DROP {objectType} {quote(release)}.{quote(t.DestinationTable)}";
                await cmd.ExecuteNonQueryAsync(ct);
                if(postgres && t.PatchDepth>0 && receipt.SharedSnapshotSchema is null)
                {
                    if(t.CompactedPartitions>0)
                    {
                        cmd.CommandText=$"DROP MATERIALIZED VIEW {quote(release)}.{quote("dx_compact_"+target.ToString("N"))}";
                        await cmd.ExecuteNonQueryAsync(ct);
                    }
                    cmd.CommandText=$"DROP MATERIALIZED VIEW {quote(release)}.{quote("dx_patch_"+target.ToString("N"))}";
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
            cmd.CommandText = $"DROP SCHEMA {quote(release)}";
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState is "55P03" or "2BP01")
        { throw new WarehouseVersionConflict("Snapshot cleanup is blocked by a reader or a dependent object."); }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 1222 or 3729 or 3732)
        { throw new WarehouseVersionConflict("Snapshot cleanup is blocked by a reader or a dependent object."); }
    }
}
