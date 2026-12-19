using System.Data.Common;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    // Each base owns its children. Never detach or rewrite a partition referenced by a reader.
    private static async Task BuildPartitionedSnapshotAsync(DbCommand cmd,Func<string,string> q,
        string release,string table,string source,string keys,int count,CancellationToken ct)
    {
        var parent=q(release)+"."+table;
        var ddl=new System.Text.StringBuilder($"CREATE TABLE {parent} (LIKE {source}) PARTITION BY HASH ({keys});");
        for(int i=0;i<count;i++)
            ddl.Append($"CREATE TABLE {q(release)}.{q("dx_part_"+i)} PARTITION OF {parent} FOR VALUES WITH (MODULUS {count}, REMAINDER {i});");
        ddl.Append($"INSERT INTO {parent} SELECT * FROM {source}; ANALYZE {parent}");
        cmd.CommandText=ddl.ToString();
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<int> CompactPartitionsAsync(DbCommand cmd,Func<string,string> q,
        string release,string table,string basis,string patch,string keys,string match,int count,CancellationToken ct)
    {
        if(count is not (16 or 64)) throw new InvalidOperationException("Unknown partition layout.");
        // Let PostgreSQL route composite keys using the same operator classes as the parent.
        var parent=cmd.CreateParameter();
        parent.ParameterName="dx_parent_oid";
        parent.Value=basis;
        cmd.Parameters.Add(parent);
        var changed=new HashSet<int>();
        try
        {
            cmd.CommandText=$"SELECT i FROM generate_series(0,{count-1}) AS bucket(i) WHERE EXISTS (SELECT FROM {patch} WHERE pg_catalog.satisfies_hash_partition(CAST(@dx_parent_oid AS regclass),{count},bucket.i,{keys}))";
            await using var rows=await cmd.ExecuteReaderAsync(ct);
            while(await rows.ReadAsync(ct)) changed.Add(rows.GetInt32(0));
        }
        finally { cmd.Parameters.Remove(parent); }
        if(changed.Count==0 || changed.Count>count/4) return 0;
        var root=basis[..^(table.Length+1)];
        string Leaf(int i)=>root+"."+q("dx_part_"+i);
        var compact=q(release)+"."+q("dx_compact_"+release["dx_release_".Length..]);
        var moved=string.Join(" UNION ALL ",changed.Order().Select(i=>$"SELECT * FROM {Leaf(i)}"));
        var retained=string.Join(" UNION ALL ",Enumerable.Range(0,count).Where(i=>!changed.Contains(i))
            .Select(i=>$"SELECT * FROM {Leaf(i)}"));
        // Index before activation. A duplicate, timeout or DDL failure rolls back the entire release.
        cmd.CommandText=$"""
            CREATE MATERIALIZED VIEW {compact} AS
              SELECT p.* FROM ({moved}) p WHERE NOT EXISTS (SELECT 1 FROM {patch} d WHERE {match})
              UNION ALL SELECT * FROM {patch};
            CREATE UNIQUE INDEX ON {compact} ({keys});
            ANALYZE {compact};
            CREATE VIEW {q(release)}.{table} AS {retained} UNION ALL SELECT * FROM {compact}
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        return changed.Count;
    }
}

