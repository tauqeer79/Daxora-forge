using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Npgsql;

namespace DataEngineering.Connectors.Sql;

public sealed partial class PostgresConnector : IWarehouseDelta
{
    // Use the same Unicode whitespace set as String.Trim. Only runtime-provided
    // whitespace code points go into this expression, never customer text.
    private static readonly string TrimCharactersSql = string.Join("||",
        Enumerable.Range(0,char.MaxValue+1).Where(i=>char.IsWhiteSpace((char)i)).Select(i=>$"chr({i})"));

    // PostgreSQL also sends a SHA-256 digest of unchanged-grain values. No raw payload in the inventory.
    // Deletions are omitted from a NEW stage. Prior releases are never modified.
    public Task<long?> CheckDeltaAsync(ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, string? after, CancellationToken ct) =>
        CheckDeltaFromAsync(this,source,destination,design,job,baseline,after,ct);

    public async Task<long?> CheckDeltaFromAsync(IConnector sourceProvider, ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, string? after, CancellationToken ct, WarehouseDeltaAudit? audit = null)
    {
        if (sourceProvider is not (PostgresConnector or SqlServer.SqlServerConnector)) return null;
        var sqlServer = sourceProvider is SqlServer.SqlServerConnector;
        var enabled=design.Steps.Where(s=>s.Enabled).ToArray();
        if(enabled.Length>0 && (sqlServer || !WarehouseDeltaAudit.CanCompareTrimSteps(design))) return null;
        var trimSteps=enabled.SelectMany(s=>s.Columns).ToHashSet(StringComparer.Ordinal);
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
        var native = !sqlServer && audit != null;
        if (!native && audit!=null) audit.FilteredAfter=null;
        var fast=audit?.FilteredAfter is not null;
        if (audit!=null && (!native || design.LookbackMinutes!=0 || design.Source.IsQuery ||
            design.Branches.Any(x=>x.Enabled) || design.QualityRules.Count!=0))
            audit.SparseStage=false;
        await using var snapshot = native ? await input.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct) : null;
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
                (c.TargetType.Type == CanonicalType.String && c.Trim && (!c.Nullable || c.Format!=null))))) return null;
        var trims=payload.Any(c=>c.TargetType.Type==CanonicalType.String && (c.Trim || trimSteps.Contains(c.TargetName)));
        if(trims)
        {
            if(!native) return null;
            await using var encoding=input.CreateCommand();
            encoding.Transaction=snapshot;
            encoding.CommandText="SHOW server_encoding";
            if((string?)await encoding.ExecuteScalarAsync(ct)!="UTF8") return null;
        }
        string Project(ColumnMapping c,string prefix)
        {
            var raw=prefix+Q(c.SourceName);
            if(c.TargetType.Type!=CanonicalType.String) return raw;
            // Mapping converts empty text to null. A later Clean step instead preserves
            // the empty string when trimming a non-empty whitespace-only input.
            if(c.Trim) return $"NULLIF(btrim({raw},{TrimCharactersSql}) COLLATE \"C\",'')";
            if(trimSteps.Contains(c.TargetName)) return $"btrim(NULLIF({raw} COLLATE \"C\",''),{TrimCharactersSql})";
            return raw;
        }
        string Digest(bool target)
        {
            // A single decimal needs no JSON record construction. Both ends
            // canonicalize scale and distinguish SQL NULL from any number.
            if (payload.Length == 1 && payload[0].TargetType.Type == CanonicalType.Decimal)
            {
                var scalar = target ? "p." + Q(payload[0].TargetName) : Project(payload[0],"");
                return $"sha256(convert_to(coalesce(trim_scale({scalar})::text,'null'),'UTF8'))";
            }
            var values = payload.Select(c => {
                var value = target ? "p." + Q(c.TargetName) : Project(c,"");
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
        // A stable ordered inventory binds the staged result to this source snapshot.
        // A later version is retried rather than mixed into the reviewed release.
        using var hash = native ? System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256) : null;
        if (native)
        {
            read.Transaction = snapshot;
            if(fast)
            {
                read.CommandText += $" WHERE {Q(marker.SourceName)}>CAST(@cut AS {markerSql})";
                read.Parameters.Add(new NpgsqlParameter("cut",audit!.FilteredAfter!));
            }
            read.CommandText += " ORDER BY " + string.Join(",",keys.Select(c=>Q(c.SourceName)));
        }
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
            // Batch the same canonical boundary bytes. Avoid one allocation
            // and one hash provider call per key field on large inventories.
            var recordSize = (keys.Length + 1) * sizeof(long) + (fingerprint ? 32 : 0);
            var buffer = hash == null ? Array.Empty<byte>() : new byte[Math.Max(65536, recordSize)];
            int used = 0;
            while (await reader.ReadAsync(ct))
            {
                if (hash != null && used + recordSize > buffer.Length)
                {
                    hash.AppendData(buffer,0,used);
                    used=0;
                }
                await copy.StartRowAsync(ct);
                for(var i=0;i<=keys.Length;i++)
                {
                    if(reader.IsDBNull(i)) throw new InvalidOperationException("Incremental keys and change markers must be populated.");
                    if (hash != null)
                    {
                        var scalar = i==keys.Length && timestamp ? reader.GetDateTime(i).Ticks : Convert.ToInt64(reader.GetValue(i));
                        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(used),scalar);
                        used += sizeof(long);
                    }
                    if(i==keys.Length && timestamp)
                        await copy.WriteAsync(reader.GetDateTime(i), NpgsqlTypes.NpgsqlDbType.Timestamp,ct);
                    else await copy.WriteAsync(Convert.ToInt64(reader.GetValue(i)),NpgsqlTypes.NpgsqlDbType.Bigint,ct);
                }
                count++;
                if (fingerprint)
                {
                    var signature=reader.GetFieldValue<byte[]>(keys.Length+1);
                    if (hash != null)
                    {
                        if (signature.Length != 32) throw new InvalidOperationException("Unexpected inventory signature size.");
                        signature.CopyTo(buffer,used);
                        used += signature.Length;
                    }
                    await copy.WriteAsync(signature, NpgsqlTypes.NpgsqlDbType.Bytea, ct);
                }
            }
            if (used > 0) hash!.AppendData(buffer,0,used);
            await copy.CompleteAsync(ct);
        }
        if (hash != null)
        {
            audit!.VerifiedInventoryRows=count;
            var signature=Convert.ToHexString(hash.GetHashAndReset());
            if (audit!.Boundary is string expected && expected!=signature)
                throw new InvalidOperationException("The source changed during extraction. Retry from the last published version.");
            audit.Boundary=signature;
        }
        var k = string.Join(",",keys.Select(x=>Q(x.TargetName)));
        var join = string.Join(" AND ",keys.Select((x,i)=>$"p.{Q(x.TargetName)}=s.{names[i]}"));
        var v = Q(marker.TargetName);
        var validatedRelation=output;
        if (baseline is Guid previous && after is string high)
        {
            var prior = Dialect.Table("dx_release_"+previous.ToString("N"),design.Target.Table);
            if(audit?.SparseStage==true) audit.SparseBaseline=previous;
            if(fast)
            {
                if(after!=audit!.FilteredAfter || design.LookbackMinutes!=0) return null;
                cmd.CommandText=$"CREATE SCHEMA IF NOT EXISTS {Q(stage)}; CREATE TABLE {output} AS SELECT * FROM {prior} {(audit.SparseStage ? "WITH NO DATA" : "")}; ALTER TABLE {output} ADD PRIMARY KEY ({k})";
                await cmd.ExecuteNonQueryAsync(ct);
                cmd.CommandText=$"SELECT count(*) FROM {output}";
                audit.StagedRows=(long)(await cmd.ExecuteScalarAsync(ct))!;
                await tx.CommitAsync(ct);
                return count;
            }
            var mismatch=$"s.v<=CAST(@high AS {markerSql}) AND (p.{v} IS DISTINCT FROM s.v{digestMismatch})";
            cmd.Parameters.AddWithValue("high",high);
            // Inventory keys are non-null. A null source key in this full join
            // identifies a deletion and must force compaction, never a repair lookup.
            cmd.CommandText=$"ANALYZE dx_keys; CREATE TEMP TABLE dx_repairs ON COMMIT DROP AS SELECT s.* FROM dx_keys s FULL JOIN {prior} p ON {join} WHERE s.k0 IS NULL OR ({mismatch})";
            await cmd.ExecuteNonQueryAsync(ct);
            cmd.CommandText="SELECT EXISTS(SELECT 1 FROM dx_repairs WHERE k0 IS NULL)";
            if((bool)(await cmd.ExecuteScalarAsync(ct))!)
            {
                if(audit!=null) audit.SparseStage=false;
                cmd.CommandText="DELETE FROM dx_repairs WHERE k0 IS NULL";
                await cmd.ExecuteNonQueryAsync(ct);
            }
            cmd.CommandText="SELECT count(*) FROM dx_repairs";
            var repairs=(long)(await cmd.ExecuteScalarAsync(ct))!;
            cmd.Parameters.Clear();
            if (repairs!=0 && (!native || design.Branches.Any(x=>x.Enabled)
                || design.Source.IsQuery || design.LookbackMinutes!=0)) return null;
            // Only generated relationship checks reverified on the complete staged output
            // can be carried over. New keys or changed references go through the full engine.
            if(repairs>0 && design.QualityRules.Any(rule=>
                rule.Kind!=QualityRuleKind.ReferenceExists || rule.Reference==null ||
                rule.Columns.Count==0 || design.WarehouseSemantics?.Relationships.Any(edge=>
                    edge.PublishedTarget!=null && edge.TargetSource==rule.Reference.ObjectPath &&
                    edge.DestinationMembers.Select(m=>m.Source).SequenceEqual(rule.Columns) &&
                    edge.Members.Select(m=>m.Target).SequenceEqual(rule.ReferenceColumns))!=true)) return null;
            cmd.CommandText = audit?.SparseStage==true
                ? $"CREATE SCHEMA IF NOT EXISTS {Q(stage)}; CREATE TABLE {output} AS SELECT * FROM {prior} WITH NO DATA"
                : $"CREATE SCHEMA IF NOT EXISTS {Q(stage)}; CREATE TABLE {output} AS SELECT p.* FROM {prior} p JOIN dx_keys s ON {join} WHERE NOT EXISTS (SELECT 1 FROM dx_repairs r WHERE {string.Join(" AND ",names.Select(n=>$"r.{n}=s.{n}"))})";
            await cmd.ExecuteNonQueryAsync(ct);
            cmd.CommandText=$"ALTER TABLE {output} ADD PRIMARY KEY ({k})";
            await cmd.ExecuteNonQueryAsync(ct);
            if (audit!=null)
            {
                cmd.CommandText=$"SELECT count(*) FROM {output}";
                audit.StagedRows=(long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            if (repairs>0)
            {
                // No source writes. Bind integer tuple values in bounded batches and transfer
                // native JSON text so decimal values never round-trip through a floating type.
                var mapped=design.Columns.Where(c=>c.Include).ToArray();
                var projection=string.Join(",",mapped.Select(c=>$"{Project(c,"a.")} AS {Q(c.TargetName)}"));
                var targets=string.Join(",",mapped.Select(c=>Q(c.TargetName)));
                var ranges=string.Join(",",names.Select(n=>$"@{n}::bigint[]"));
                var match=string.Join(" AND ",keys.Select((c,i)=>$"a.{Q(c.SourceName)}=r.{names[i]}"));
                read.CommandText=$"SELECT row_to_json(t)::text FROM (SELECT {projection} FROM {InputName(schema)}.{InputName(name)} a JOIN unnest({ranges}) r({fields}) ON {match}) t";
                cmd.CommandText=$"DECLARE repair_cursor CURSOR FOR SELECT {fields} FROM dx_repairs";
                await cmd.ExecuteNonQueryAsync(ct);
                while(audit!.RepairedRows<repairs)
                {
                    var ids=names.Select(_=>new List<long>()).ToArray();
                    cmd.CommandText="FETCH FORWARD 256 FROM repair_cursor";
                    await using(var batch=await cmd.ExecuteReaderAsync(ct))
                        while(await batch.ReadAsync(ct))
                            for(var i=0;i<ids.Length;i++) ids[i].Add(batch.GetInt64(i));
                    if(ids[0].Count==0) throw new InvalidOperationException("Incomplete repair inventory.");
                    read.Parameters.Clear();
                    for(int i=0;i<ids.Length;i++) read.Parameters.Add(new NpgsqlParameter(names[i],ids[i].ToArray()));
                    var rows=new List<string>();
                    await using(var batch=await read.ExecuteReaderAsync(ct))
                        while(await batch.ReadAsync(ct)) rows.Add(batch.GetString(0));
                    if(rows.Count!=ids[0].Count) throw new InvalidOperationException("Source repair keys are not unique and complete.");
                    cmd.CommandText=$"INSERT INTO {output} ({targets}) SELECT {targets} FROM jsonb_populate_recordset(NULL::{output},CAST(@rows AS jsonb))";
                    cmd.Parameters.AddWithValue("rows","["+string.Join(",",rows)+"]");
                    var written=await cmd.ExecuteNonQueryAsync(ct);
                    if(written!=rows.Count) throw new InvalidOperationException("Incomplete historical repair.");
                    audit.RepairedRows+=written;
                    cmd.Parameters.Clear();
                }
                if (design.QualityRules.Count>0)
                {
                    var changed=string.Join(" OR ",design.QualityRules.SelectMany(r=>r.Columns).Distinct()
                        .Select(c=>$"n.{Q(c)} IS DISTINCT FROM p.{Q(c)}"));
                    var repairedJoin=string.Join(" AND ",keys.Select((x,i)=>$"n.{Q(x.TargetName)}=s.{names[i]}"));
                    cmd.CommandText=$"SELECT EXISTS(SELECT 1 FROM dx_repairs s JOIN {output} n ON {repairedJoin} LEFT JOIN {prior} p ON {join} WHERE p.{Q(keys[0].TargetName)} IS NULL OR {changed})";
                    if ((bool)(await cmd.ExecuteScalarAsync(ct))!) return null;
                }
            }
        }
        else
        {
            var compared=output;
            if(!fast && audit?.SparseStage==true)
            {
                if(audit.SparseBaseline is not Guid origin) throw new InvalidOperationException("Missing historical baseline.");
                var prior=Dialect.Table("dx_release_"+origin.ToString("N"),design.Target.Table);
                var match=string.Join(" AND ",keys.Select(c=>$"b.{Q(c.TargetName)}=d.{Q(c.TargetName)}"));
                compared=$"(SELECT b.* FROM {prior} b WHERE NOT EXISTS(SELECT 1 FROM {output} d WHERE {match}) UNION ALL SELECT * FROM {output})";
                validatedRelation=compared+" verified";
            }
            if(fast && !audit!.SparseStage)
            {
                cmd.Parameters.AddWithValue("cut",audit!.FilteredAfter!);
                compared=$"(SELECT * FROM {output} WHERE {v}>CAST(@cut AS {markerSql}))";
            }
            // Count the same joined stream as the mismatch check. Any unmatched
            // member fails independently. With no misses, each unique inventory
            // key must account for exactly one destination record.
            cmd.CommandText = $"SELECT count(*)<>@n OR count(*) FILTER (WHERE s.k0 IS NULL OR p.{Q(keys[0].TargetName)} IS NULL OR s.v IS DISTINCT FROM p.{v}{digestMismatch})>0 FROM dx_keys s FULL JOIN {compared} p ON {join}";
            cmd.Parameters.AddWithValue("n",count);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Staging keys, fingerprints or change markers differ from the source. Publication withheld.");
        }
        // Supplement exact per-key checks with independent native monthly controls. Never
        // mix currencies, sum snapshots or infer a business date from a technical marker.
        if(native && !fast && !baseline.HasValue && db.PostgreSqlVersion.Major>=14 &&
            ((NpgsqlConnection)input).PostgreSqlVersion.Major>=14 &&
            design.WarehouseSemantics is { Role:"Fact" } fact)
        {
            var dates=payload.Where(c=>c.TargetType.Type==CanonicalType.Date && fact.SourceColumns.Any(x=>
                x.SourceName==c.SourceName && x.DateRole=="CalendarDate")).ToList();
            var amounts=payload.Where(c=>c.TargetType.Type==CanonicalType.Decimal && fact.SourceColumns.Any(x=>
                x.SourceName==c.SourceName && x.Role=="Measure" && x.Aggregation=="Sum" &&
                x.AggregationContextSources.Count==0 && x.MeasurementContext==null)).ToList();
            if(dates.Count==1 && amounts.Count==1)
            {
                async Task<List<WarehousePeriodControl>> Controls(System.Data.Common.DbCommand query,bool target)
                {
                    string Column(ColumnMapping column)=>Q(target?column.TargetName:column.SourceName);
                    var relation=target?validatedRelation:Q(schema)+"."+Q(name);
                    var key=string.Join(",",keys.Select(Column));
                    var amount=Column(amounts[0]);
                    query.Parameters.Clear();
                    query.CommandText=$"""
                        SELECT coalesce(to_char({Column(dates[0])},'YYYY-MM'),'undated') AS period,
                          count(*), count({amount}),
                          bit_xor(('x'||substr(encode(sha256(convert_to(ROW({key})::text,'UTF8')),'hex'),1,16))::bit(64))::text,
                          trim_scale(sum({amount}))::text
                        FROM {relation} GROUP BY 1
                        """;
                    var results=new List<WarehousePeriodControl>();
                    await using var periods=await query.ExecuteReaderAsync(ct);
                    while(await periods.ReadAsync(ct))
                        results.Add(new(periods.GetString(0),periods.GetInt64(1),periods.GetInt64(2),
                            periods.GetString(3),periods.IsDBNull(4)?null:periods.GetString(4)));
                    return results.OrderBy(x=>x.Period,StringComparer.Ordinal).ToList();
                }
                var expected=await Controls(read,false);
                var actual=await Controls(cmd,true);
                if(!expected.SequenceEqual(actual))
                    throw new InvalidOperationException("Monthly key or amount controls differ. Publication withheld.");
                audit!.ControlMeasure=amounts[0].TargetName;
                audit.PeriodControls=actual;
            }
        }
        if(fast || (baseline==null && audit?.SparseStage==true))
        {
            cmd.CommandText=$"SELECT count(*) FROM {output}";
            count=(long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await tx.CommitAsync(ct);
        return count;
    }
}
