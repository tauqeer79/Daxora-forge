using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Npgsql;

namespace DataEngineering.Connectors.Sql;

public sealed partial class PostgresConnector : IWarehouseDelta
{
    // Only the key and change sequence cross the wire during the inventory scan.
    // Deletions are omitted from a NEW stage. Prior releases are never modified.
    public async Task<long?> CheckDeltaAsync(ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, long? after, CancellationToken ct)
    {
        var key = design.Columns.Single(c => c.Include && c.IsKey);
        var marker = design.Columns.Single(c => c.Include && c.TargetName == design.WatermarkColumn);
        var (schema, name) = ConnectorExtensions.SplitObjectPath(design.Source.ObjectPath);
        string Q(string value) => Dialect.Quote(value);
        var stage = "dx_stage_" + job.ToString("N");
        if (design.Target.Schema != stage || string.IsNullOrEmpty(schema)) throw new InvalidOperationException("Invalid incremental scope.");
        var output = Dialect.Table(stage, design.Target.Table);
        await using var input = Open(source);
        await using var db = (NpgsqlConnection)Open(destination);
        await input.OpenAsync(ct);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1,destination.Timeout.TotalSeconds);
        cmd.CommandText = "CREATE TEMP TABLE dx_keys(k bigint primary key, v bigint not null) ON COMMIT DROP";
        await cmd.ExecuteNonQueryAsync(ct);
        await using var read = input.CreateCommand();
        read.CommandTimeout = (int)Math.Max(1,source.Timeout.TotalSeconds);
        read.CommandText = $"SELECT {Q(key.SourceName)}, {Q(marker.SourceName)} FROM {Dialect.Table(schema,name)}";
        long count = 0;
        await using (var reader = await read.ExecuteReaderAsync(ct))
        await using (var copy = await db.BeginBinaryImportAsync("COPY dx_keys(k,v) FROM STDIN (FORMAT BINARY)",ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1)) throw new InvalidOperationException("Incremental keys and change markers must be populated.");
                await copy.StartRowAsync(ct);
                await copy.WriteAsync(Convert.ToInt64(reader.GetValue(0)),NpgsqlTypes.NpgsqlDbType.Bigint,ct);
                await copy.WriteAsync(Convert.ToInt64(reader.GetValue(1)),NpgsqlTypes.NpgsqlDbType.Bigint,ct);
                count++;
            }
            await copy.CompleteAsync(ct);
        }
        var k = Q(key.TargetName);
        var v = Q(marker.TargetName);
        if (baseline is Guid previous && after is long high)
        {
            var prior = Dialect.Table("dx_release_"+previous.ToString("N"),design.Target.Table);
            cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM dx_keys s LEFT JOIN {prior} p ON p.{k}=s.k WHERE s.v<=@high AND p.{v} IS DISTINCT FROM s.v)";
            cmd.Parameters.AddWithValue("high",high);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) return null; // retroactive marker: full read
            cmd.Parameters.Clear();
            cmd.CommandText = $"CREATE SCHEMA IF NOT EXISTS {Q(stage)}; CREATE TABLE {output} AS SELECT p.* FROM {prior} p JOIN dx_keys s ON p.{k}=s.k; ALTER TABLE {output} ADD PRIMARY KEY ({k})";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        else
        {
            cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM dx_keys s FULL JOIN {output} p ON p.{k}=s.k WHERE s.k IS NULL OR p.{k} IS NULL OR s.v IS DISTINCT FROM p.{v}) OR (SELECT count(*) FROM {output})<>@n";
            cmd.Parameters.AddWithValue("n",count);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Staging keys or change markers differ from the source. Publication withheld.");
        }
        await tx.CommitAsync(ct);
        return count;
    }
}
