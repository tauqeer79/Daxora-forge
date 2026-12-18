using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Npgsql;

namespace DataEngineering.Connectors.Sql;

public sealed partial class PostgresConnector : IWarehouseDelta
{
    // PostgreSQL also sends a SHA-256 digest of unchanged-grain values. No raw payload in the inventory.
    // Deletions are omitted from a NEW stage. Prior releases are never modified.
    public Task<long?> CheckDeltaAsync(ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, string? after, CancellationToken ct) =>
        CheckDeltaFromAsync(this,source,destination,design,job,baseline,after,ct);

    public async Task<long?> CheckDeltaFromAsync(IConnector sourceProvider, ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, string? after, CancellationToken ct)
    {
        if (sourceProvider is not (PostgresConnector or SqlServer.SqlServerConnector)) return null;
        var sqlServer = sourceProvider is SqlServer.SqlServerConnector;
        var keys = design.Columns.Where(c => c.Include && c.IsKey).ToArray();
        if (keys.Length == 0) return null;
        var marker = design.Columns.Single(c => c.Include && c.TargetName == design.WatermarkColumn);
        var (schema, name) = ConnectorExtensions.SplitObjectPath(design.Source.ObjectPath);
        string Q(string value) => Dialect.Quote(value);
        var stage = "dx_stage_" + job.ToString("N");
        if (design.Target.Schema != stage || string.IsNullOrEmpty(schema)) throw new InvalidOperationException("Invalid incremental scope.");
        var output = Dialect.Table(stage, design.Target.Table);
        await using System.Data.Common.DbConnection input = sqlServer
            ? new Microsoft.Data.SqlClient.SqlConnection(SqlServer.SqlServerConnector.BuildConnectionString(source))
            : Open(source);
        await using var db = (NpgsqlConnection)Open(destination);
        await input.OpenAsync(ct);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = (int)Math.Max(1,destination.Timeout.TotalSeconds);
        var timestamp = marker.TargetType.Type == CanonicalType.DateTime;
        var markerSql = timestamp ? "timestamp" : "bigint";
        var names = Enumerable.Range(0,keys.Length).Select(i => $"k{i}").ToArray();
        var fields = string.Join(",",names);
        var definitions = string.Join(",",names.Select(n => n+" bigint not null"));
        // Compare native like-for-like values only. Fail back to a complete read when a
        // transformation would require emulating the engine's conversion semantics in SQL.
        var payload = design.Columns.Where(c => c.Include && !c.IsKey && c != marker).ToArray();
        var fingerprint = !sqlServer && payload.Length != 0;
        if (fingerprint && (db.PostgreSqlVersion.Major < 13 ||
            ((NpgsqlConnection)input).PostgreSqlVersion.Major < 13 || payload.Any(c =>
                c.SourceCanonical != c.TargetType.Type ||
                c.TargetType.Type is not (CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Boolean
                    or CanonicalType.Decimal or CanonicalType.Date or CanonicalType.DateTime or CanonicalType.String) ||
                (c.TargetType.Type == CanonicalType.String && c.Trim)))) return null;
        string Digest(bool target)
        {
            var values = payload.Select(c => {
                var value = target ? "p." + Q(c.TargetName) : Q(c.SourceName);
                return c.TargetType.Type == CanonicalType.Decimal ? $"trim_scale({value})" : value;
            });
            return $"sha256(convert_to(to_jsonb(ROW({string.Join(",",values)}))::text,'UTF8'))";
        }
        var digestColumn = fingerprint ? ", signature bytea NOT NULL" : "";
        var digestField = fingerprint ? ",signature" : "";
        var digestRead = fingerprint ? ", " + Digest(false) : "";
        var digestMismatch = fingerprint ? " OR s.signature IS DISTINCT FROM " + Digest(true) : "";
        cmd.CommandText = $"CREATE TEMP TABLE dx_keys({definitions}, v {markerSql} not null{digestColumn}, PRIMARY KEY ({fields})) ON COMMIT DROP";
        await cmd.ExecuteNonQueryAsync(ct);
        await using var read = input.CreateCommand();
        read.CommandTimeout = (int)Math.Max(1,source.Timeout.TotalSeconds);
        string InputName(string value) => sqlServer ? SqlServer.SqlServerTypes.Quote(value) : Q(value);
        read.CommandText = $"SELECT {string.Join(",",keys.Select(k=>InputName(k.SourceName)))}, {InputName(marker.SourceName)}{digestRead} FROM {InputName(schema)}.{InputName(name)}";
        long count = 0;
        await using (var reader = await read.ExecuteReaderAsync(ct))
        await using (var copy = await db.BeginBinaryImportAsync($"COPY dx_keys({fields},v{digestField}) FROM STDIN (FORMAT BINARY)",ct))
        {
            // Readers returning floating point, strings or zoned timestamps must not be coerced into a different grain.
            bool Integer(int i) => reader.GetDataTypeName(i) is "smallint" or "integer" or "int" or "bigint";
            if (Enumerable.Range(0,keys.Length).Any(i=>!Integer(i)) ||
                (timestamp ? reader.GetDataTypeName(keys.Length)!=(sqlServer ? "datetime2" : "timestamp without time zone")
                           : !Integer(keys.Length))) return null;
            // PostgreSQL cannot preserve the seventh fractional digit of datetime2(7).
            if (timestamp && sqlServer && System.Data.Common.DbDataReaderExtensions.GetColumnSchema(reader)[keys.Length].NumericScale is not (>=0 and <=6))
                return null;
            while (await reader.ReadAsync(ct))
            {
                await copy.StartRowAsync(ct);
                for(var i=0;i<=keys.Length;i++)
                {
                    if(reader.IsDBNull(i)) throw new InvalidOperationException("Incremental keys and change markers must be populated.");
                    if(i==keys.Length && timestamp)
                        await copy.WriteAsync(reader.GetDateTime(i), NpgsqlTypes.NpgsqlDbType.Timestamp,ct);
                    else await copy.WriteAsync(Convert.ToInt64(reader.GetValue(i)),NpgsqlTypes.NpgsqlDbType.Bigint,ct);
                }
                count++;
                if (fingerprint) await copy.WriteAsync(reader.GetFieldValue<byte[]>(keys.Length+1), NpgsqlTypes.NpgsqlDbType.Bytea, ct);
            }
            await copy.CompleteAsync(ct);
        }
        var k = string.Join(",",keys.Select(x=>Q(x.TargetName)));
        var join = string.Join(" AND ",keys.Select((x,i)=>$"p.{Q(x.TargetName)}=s.{names[i]}"));
        var v = Q(marker.TargetName);
        if (baseline is Guid previous && after is string high)
        {
            var prior = Dialect.Table("dx_release_"+previous.ToString("N"),design.Target.Table);
            // Most refreshes have zero retroactive markers. EXISTS can optimize for an early
            // hit and rescan an unindexed release once per key. Cost the full comparison.
            cmd.CommandText = $"SELECT COUNT(*) > 0 FROM dx_keys s LEFT JOIN {prior} p ON {join} WHERE s.v<=CAST(@high AS {markerSql}) AND (p.{v} IS DISTINCT FROM s.v{digestMismatch})";
            cmd.Parameters.AddWithValue("high",high);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) return null; // retroactive marker: full read
            cmd.Parameters.Clear();
            cmd.CommandText = $"CREATE SCHEMA IF NOT EXISTS {Q(stage)}; CREATE TABLE {output} AS SELECT p.* FROM {prior} p JOIN dx_keys s ON {join}; ALTER TABLE {output} ADD PRIMARY KEY ({k})";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        else
        {
            cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM dx_keys s FULL JOIN {output} p ON {join} WHERE s.k0 IS NULL OR p.{Q(keys[0].TargetName)} IS NULL OR s.v IS DISTINCT FROM p.{v}{digestMismatch}) OR (SELECT count(*) FROM {output})<>@n";
            cmd.Parameters.AddWithValue("n",count);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Staging keys, fingerprints or change markers differ from the source. Publication withheld.");
        }
        await tx.CommitAsync(ct);
        return count;
    }
}
