using System.Data.Common;
using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static class WarehousePublicationStore
{
    internal const string TableName = "daxora_warehouse_publications_v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<PublishedWarehouse> SaveAsync(DbConnection db, string table, bool postgres,
        PublishedWarehouse publication, TimeSpan timeout, CancellationToken ct)
    {
        await using var connection = db;
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1, timeout.TotalSeconds);
        void Parameter(string name, object value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            cmd.Parameters.Add(p);
        }
        Parameter("resource", "Daxora.WarehousePublication." + table);
        cmd.CommandText = postgres ? "SELECT pg_advisory_xact_lock(hashtext(@resource))" : """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=30000;
            IF @result < 0 THROW 51000, 'Unable to acquire warehouse publication lock.', 1;
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
        if (!postgres) Parameter("objectName", table);
        cmd.CommandText = postgres
            ? $"CREATE TABLE IF NOT EXISTS {table} (publication_id uuid PRIMARY KEY, model_id uuid NOT NULL, validated_at timestamptz NOT NULL, manifest jsonb NOT NULL)"
            : $"IF OBJECT_ID(@objectName, 'U') IS NULL CREATE TABLE {table} (publication_id uniqueidentifier PRIMARY KEY, model_id uniqueidentifier NOT NULL, validated_at datetimeoffset NOT NULL, manifest nvarchar(max) NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
        Parameter("id", publication.PublicationId);
        cmd.CommandText = $"SELECT {(postgres ? "manifest::text" : "manifest")} FROM {table} WHERE publication_id=@id";
        if (await cmd.ExecuteScalarAsync(ct) is string saved)
        {
            var receipt = JsonSerializer.Deserialize<PublishedWarehouse>(saved, Json);
            if (receipt?.ModelId != publication.ModelId || receipt.ExecutionId != publication.ExecutionId ||
                !receipt.Tables.Select(t => t.RunId).ToHashSet().SetEquals(publication.Tables.Select(t => t.RunId)))
                throw new InvalidOperationException("The existing publication receipt refers to a different execution.");
            await tx.CommitAsync(ct);
            return receipt;
        }
        Parameter("model", publication.ModelId);
        Parameter("at", publication.ValidatedAt.ToUniversalTime());
        Parameter("manifest", JsonSerializer.Serialize(publication, Json));
        cmd.CommandText = $"INSERT INTO {table} (publication_id, model_id, validated_at, manifest) VALUES (@id,@model,@at,{(postgres ? "CAST(@manifest AS jsonb)" : "@manifest")})";
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return publication;
    }
}
