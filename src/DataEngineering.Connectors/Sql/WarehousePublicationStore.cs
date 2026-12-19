using System.Data.Common;
using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    internal const string TableName = "daxora_warehouse_publications_v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<PublishedWarehouse> SaveAsync(DbConnection db, string table, bool postgres,
        PublishedWarehouse publication, TimeSpan timeout, CancellationToken ct, string? servingSchema = null, Func<string,string>? quote = null,
        bool reuseVerifiedSnapshots = false)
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
        await LockPublicationAsync(cmd, table, postgres, ct);
        cmd.Parameters.Clear();
        if (servingSchema is not null)
        {
            if (servingSchema.StartsWith("dx_stage_", StringComparison.OrdinalIgnoreCase) ||
                servingSchema.StartsWith("dx_release_", StringComparison.OrdinalIgnoreCase) ||
                (postgres ? System.Text.Encoding.UTF8.GetByteCount(servingSchema) > 63 : servingSchema.Length > 128))
                throw new InvalidOperationException("Choose a valid dedicated publication schema.");
            if (!postgres) { Parameter("schema", servingSchema); Parameter("quoted", quote!(servingSchema)); }
            cmd.CommandText = postgres ? $"CREATE SCHEMA IF NOT EXISTS {quote!(servingSchema)}"
                : "IF SCHEMA_ID(@schema) IS NULL EXEC(N'CREATE SCHEMA ' + @quoted)";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        if (!postgres) Parameter("objectName", table);
        cmd.CommandText = postgres
            ? $"CREATE TABLE IF NOT EXISTS {table} (publication_id uuid PRIMARY KEY, model_id uuid NOT NULL, validated_at timestamptz NOT NULL, manifest jsonb NOT NULL)"
            : $"IF OBJECT_ID(@objectName, 'U') IS NULL CREATE TABLE {table} (publication_id uniqueidentifier PRIMARY KEY, model_id uniqueidentifier NOT NULL, validated_at datetimeoffset NOT NULL, manifest nvarchar(max) NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
        if (servingSchema is not null)
        {
            await EnsureRollbackColumnAsync(cmd, table, postgres, ct);
            // One historical receipt is current. Upgrade catalogs written by earlier versions under
            // the same publish lock. Existing unmanaged tables are never converted to serving views.
            if (!postgres) Parameter("objectName", table);
            cmd.CommandText = postgres
                ? $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS is_active boolean NOT NULL DEFAULT false"
                : $"IF COL_LENGTH(@objectName, 'is_active') IS NULL ALTER TABLE {table} ADD is_active bit NOT NULL DEFAULT 0 WITH VALUES";
            await cmd.ExecuteNonQueryAsync(ct);
            cmd.Parameters.Clear();
        }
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
        if (servingSchema is not null)
        {
            var stage = "dx_stage_" + publication.PublicationId.ToString("N");
            var release = "dx_release_" + publication.PublicationId.ToString("N");
            if (publication.Tables.Count == 0 || publication.Tables.Any(t => t.DestinationSchema != stage))
                throw new InvalidOperationException("Only isolated, verified staging tables can be activated.");
            cmd.CommandText = postgres ? $"SELECT manifest::text FROM {table} ORDER BY is_active DESC, validated_at DESC LIMIT 1"
                : $"SELECT TOP (1) manifest FROM {table} ORDER BY is_active DESC, validated_at DESC";
            var prior = await cmd.ExecuteScalarAsync(ct) as string;
            if (publication.RequestedAt.HasValue)
            {
                cmd.CommandText = $"SELECT COUNT(*) FROM {table} WHERE is_active={(postgres ? "true" : "1")} AND last_rollback_at > @requested";
                Parameter("requested", publication.RequestedAt.Value.ToUniversalTime());
                if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) != 0)
                    throw new InvalidOperationException("A rollback superseded this request. Review the current warehouse.");
                cmd.Parameters.Clear();
            }
            var previous = prior is null ? null : JsonSerializer.Deserialize<PublishedWarehouse>(prior, Json);
            if (publication.PreviousPublicationId.HasValue && publication.PreviousPublicationId != previous?.PublicationId)
                throw new InvalidOperationException("The prior warehouse version changed. Refresh from the active version.");
            if (previous?.RequestedAt > publication.RequestedAt)
                throw new InvalidOperationException("A newer approved publication is already active.");
            if (previous is not null && (previous.ModelId != publication.ModelId ||
                previous.Tables.ExceptBy(publication.Tables.Select(t => t.DestinationTable), t => t.DestinationTable).Any()))
                throw new InvalidOperationException("Changing ownership or retiring published tables requires an explicit migration.");
            cmd.Parameters.Clear();
            cmd.CommandText = $"CREATE SCHEMA {quote!(release)}";
            await cmd.ExecuteNonQueryAsync(ct);
            var sources = publication.Tables.Select(t => quote(stage) + "." + quote(t.DestinationTable)).Order(StringComparer.Ordinal);
            cmd.CommandText = postgres ? $"LOCK TABLE {string.Join(", ", sources)} IN SHARE MODE"
                : string.Join(";", sources.Select(source => $"SELECT COUNT_BIG(*) FROM {source} WITH (TABLOCK,HOLDLOCK)"));
            await cmd.ExecuteNonQueryAsync(ct);
            // Stage writers are excluded for the remainder of activation. Recheck row counts and
            // composite references under those same locks before copying the immutable version.
            var count = postgres ? "COUNT(*)" : "COUNT_BIG(*)";
            var stagedTables = publication.Tables.ToDictionary(t => stage + "." + t.DestinationTable,
                t => quote(stage) + "." + quote(t.DestinationTable), StringComparer.Ordinal);
            async Task<long> CountAsync(string query)
            {
                cmd.CommandText = query;
                return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            }
            foreach (var t in publication.Tables)
                if (await CountAsync($"SELECT {count} FROM {stagedTables[stage + "." + t.DestinationTable]}") != t.RowsWritten)
                    throw new InvalidOperationException($"Staging row count changed before activation of {t.DestinationTable}.");
            foreach(var summary in publication.Tables.Where(t=>t.Semantics.Summary!=null))
                await ValidateSummaryAsync(cmd,publication,summary,stage,postgres,quote!,ct);
            foreach (var edge in publication.ReferenceChecks)
            {
                if (!stagedTables.ContainsKey(edge.Source) || !stagedTables.ContainsKey(edge.Target))
                    throw new InvalidOperationException("A relationship references a table outside the staged release.");
                var result = await CompositeCatalogEvidence.MeasureAsync(cmd, edge.Source, edge.Target, edge.Members.ToList(),
                    null, quote, postgres ? CatalogMeasureDialect.PostgreSql : CatalogMeasureDialect.SqlServer, ct, includeEmpty: true);
                if (result is null || result.ComparedRows != edge.ComparedRows || result.OrphanRows != edge.OrphanRows ||
                    result.NullRows != edge.NullRows || result.DistinctTuples != edge.DistinctKeys || result.MatchedTuples != edge.MatchedKeys)
                    throw new InvalidOperationException($"Staged relationship changed before activation of {edge.Source}.");
            }
            publication=publication.ServingProjection(previous);
            // Never accept physical lineage from a caller, including replays of a prior plan.
            publication=publication with {Tables=publication.Tables.Select(t=>t with {
                PatchBaseVersion=null, PatchRows=null, BasePartitions=0, CompactedPartitions=0 }).ToList()};
            var sparse = publication.Tables.Any(t=>t.PatchDepth>0);
            if(sparse && (!postgres || publication.Tables.Count!=1 || previous?.Tables.Count!=1 ||
                previous.PublicationId!=publication.PreviousPublicationId || publication.ReferenceChecks.Count!=0))
                throw new InvalidOperationException("A sparse release requires one independently verified predecessor.");
            var shared = postgres && !sparse && reuseVerifiedSnapshots
                ? await VerifiedBackingSnapshotAsync(cmd, stage, previous, publication, quote!, ct)
                : null;
            foreach (var item in publication.Tables.OrderBy(t => t.DestinationTable, StringComparer.Ordinal))
            {
                var name = quote(item.DestinationTable);
                // A separate materialized copy prevents later pipeline edits or executions from mutating an active release.
                cmd.CommandText = shared is not null ? $"CREATE VIEW {quote(release)}.{name} AS SELECT * FROM {quote(shared)}.{name}"
                    : postgres ? $"CREATE MATERIALIZED VIEW {quote(release)}.{name} AS SELECT * FROM {quote(stage)}.{name}"
                    : $"SELECT * INTO {quote(release)}.{name} FROM {quote(stage)}.{name}";
                if(sparse)
                {
                    var priorTable = previous!.Tables.Single();
                    if(item.SnapshotKeys.Length==0 || priorTable.PatchDepth>=8 ||
                       !item.SnapshotKeys.SequenceEqual(priorTable.SnapshotKeys) || item.StartedAfter!=priorTable.Watermark ||
                       priorTable.DestinationTable!=item.DestinationTable || priorTable.SourceObject!=item.SourceObject ||
                       item.RowsWritten!=item.DeltaWrites+(item.HistoricalRepairRows??0) || item.RowsRejected!=0 ||
                       previous.ReleaseSchema!="dx_release_"+previous.PublicationId.ToString("N"))
                        throw new InvalidOperationException("The incremental baseline changed. Reconcile the warehouse first.");
                    // Materialize the patch before exposing it. Later edits to staging cannot affect readers.
                    var patch=quote(release)+"."+quote("dx_patch_"+publication.PublicationId.ToString("N"));
                    var basis=quote(previous.ReleaseSchema)+"."+name;
                    var priorColumns=await ColumnsAsync(cmd,basis,ct);
                    var patchColumns=await ColumnsAsync(cmd,quote(stage)+"."+name,ct);
                    if(!priorColumns.SequenceEqual(patchColumns))
                        throw new InvalidOperationException("The column layout changed. Run a complete reconciliation first.");
                    // A validated empty patch has the same contents as its immutable parent.
                    // Anchor repeated quiet releases directly to the backing version, without
                    // adding empty anti-joins or consuming the patch budget.
                    if(item.RowsWritten==0)
                    {
                        shared=previous.SharedSnapshotSchema ?? previous.ReleaseSchema;
                        if(!shared.StartsWith("dx_release_",StringComparison.Ordinal) ||
                           !Guid.TryParseExact(shared["dx_release_".Length..],"N",out _))
                            throw new InvalidOperationException("Invalid backing release.");
                        cmd.CommandText=$"CREATE VIEW {quote(release)}.{name} AS SELECT * FROM {quote(shared)}.{name}";
                        await cmd.ExecuteNonQueryAsync(ct);
                        publication=publication with {Tables=[item with {
                            RowsWritten=priorTable.RowsWritten, PatchDepth=priorTable.PatchDepth,
                            PatchBaseVersion=priorTable.PatchBaseVersion, PatchRows=priorTable.PatchRows, BasePartitions=priorTable.BasePartitions }]};
                    }
                    else
                    {
                        var keys=string.Join(",",item.SnapshotKeys.Select(quote));
                        var match=string.Join(" AND ",item.SnapshotKeys.Select(k=>$"p.{quote(k)}=d.{quote(k)}"));
                        var incoming=quote(stage)+"."+name;
                        // An uncorrelated semi-join over a UNION ALL release can scan the
                        // entire fact even for two keys. Preserve indexed per-key probes on
                        // small deltas only. Let PostgreSQL plan bulk batches normally.
                        var probe=item.RowsWritten<=10_000 ? " OFFSET 0" : "";
                        var replaced=await CountAsync($"SELECT count(*) FROM {incoming} d WHERE EXISTS (SELECT 1 FROM {basis} p WHERE {match}{probe})");
                        // Rebuild only a small overlay. The previous version and its index remain
                        // independent for rollback. Keep larger overlays on the bounded chain.
                        var baseVersion=previous.PublicationId;
                        var depth=priorTable.PatchDepth+1;
                        var patchSql=$"SELECT * FROM {incoming}";
                        const int maxOverlayRows=50_000;
                        if(priorTable.PatchBaseVersion is Guid root && priorTable.PatchRows is >0 and <=maxOverlayRows &&
                           item.RowsWritten<=maxOverlayRows && priorTable.PatchDepth>0)
                        {
                            var owner=previous.SharedSnapshotSchema ?? previous.ReleaseSchema;
                            if(!owner.StartsWith("dx_release_",StringComparison.Ordinal) ||
                               !Guid.TryParseExact(owner["dx_release_".Length..],"N",out var patchOwner))
                                throw new InvalidOperationException("Invalid patch owner.");
                            var oldPatch=quote(owner)+"."+quote("dx_patch_"+patchOwner.ToString("N"));
                            patchSql+=$" UNION ALL SELECT p.* FROM {oldPatch} p WHERE NOT EXISTS (SELECT 1 FROM {incoming} d WHERE {match})";
                            baseVersion=root;
                            depth=priorTable.PatchDepth;
                            basis=quote("dx_release_"+root.ToString("N"))+"."+name;
                        }
                        cmd.CommandText=$"CREATE MATERIALIZED VIEW {patch} AS {patchSql}; CREATE UNIQUE INDEX ON {patch} ({keys}); ANALYZE {patch}";
                        await cmd.ExecuteNonQueryAsync(ct);
                        var patchRows=depth==priorTable.PatchDepth ? await CountAsync($"SELECT count(*) FROM {patch}") : item.RowsWritten;
                        var keep=$"NOT EXISTS (SELECT 1 FROM {patch} d WHERE {match})";
                        // A tiny immutable integer patch can use a parallel-safe filter instead
                        // of probing a hash table for every detail row. Never inline text keys.
                        if(patchRows is >0 and <=4 && item.SnapshotKeys.Length<=4 &&
                           item.SnapshotKeys.All(k=>patchColumns.Any(c=>c.Name==k && c.Type is "integer" or "smallint" or "bigint")))
                        {
                            cmd.CommandText=$"SELECT {keys} FROM {patch} LIMIT 5";
                            var values=item.SnapshotKeys.Select(_=>new SortedSet<long>()).ToArray();
                            int observed=0;
                            await using(var rows=await cmd.ExecuteReaderAsync(ct))
                            {
                                while(await rows.ReadAsync(ct))
                                {
                                    observed++;
                                    for(int i=0;i<rows.FieldCount;i++)
                                        values[i].Add(Convert.ToInt64(rows.GetValue(i),System.Globalization.CultureInfo.InvariantCulture));
                                }
                            }
                            if(observed!=patchRows) throw new InvalidOperationException("Patch cardinality changed before activation.");
                            // Only factor a single varying axis. Independent IN lists over
                            // several varying axes would also remove untouched cross-pairs.
                            if(values.Count(set=>set.Count>1)<=1)
                            {
                                var axes=Enumerable.Range(0,values.Length).OrderByDescending(i=>values[i].Count);
                                var terms=axes.Select(i=>{
                                    var literals=values[i].Select(v=>v.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                    return $"p.{quote(item.SnapshotKeys[i])} NOT IN ({string.Join(",",literals)})";
                                });
                                keep="("+string.Join(" OR ",terms.Concat(item.SnapshotKeys.Select(k=>$"p.{quote(k)} IS NULL")))+")";
                            }
                        }
                        // Only a flattened patch contains every change since its immutable root.
                        var partitions=depth==1 ? priorTable.BasePartitions : 0;
                        var compacted=partitions>0 && patchRows<=512
                            ? await CompactPartitionsAsync(cmd,quote,release,name,basis,patch,keys,match,partitions,ct) : 0;
                        if(compacted==0)
                        {
                            cmd.CommandText=$"CREATE VIEW {quote(release)}.{name} AS SELECT p.* FROM {basis} p WHERE {keep} UNION ALL SELECT * FROM {patch}";
                            await cmd.ExecuteNonQueryAsync(ct);
                        }
                        publication=publication with {Tables=[item with {
                            RowsWritten=checked(priorTable.RowsWritten-replaced+item.RowsWritten),
                            PatchDepth=depth, PatchRows=patchRows, PatchBaseVersion=baseVersion, BasePartitions=partitions, CompactedPartitions=compacted }]};
                    }
                }
                else
                {
                    var createSnapshot=cmd.CommandText;
                    int partitions=0;
                    if(postgres && shared==null && publication.Tables.Count==1 && item.RowsWritten>=100_000 &&
                        item.SnapshotKeys.Length is >0 and <=4 && item.Semantics.Summary==null && int.TryParse(db.ServerVersion.Split('.')[0],out var version) && version>=14)
                    {
                        var source=quote(stage)+"."+name;
                        var layout=await ColumnsAsync(cmd,source,ct);
                        if(item.SnapshotKeys.All(k=>layout.Any(c=>c.Name==k && c.Type is "integer" or "smallint" or "bigint")))
                        {
                            partitions=item.RowsWritten>=5_000_000?64:16;
                            await BuildPartitionedSnapshotAsync(cmd,quote,release,name,source,
                                string.Join(",",item.SnapshotKeys.Select(quote)),partitions,ct);
                            publication=publication with {Tables=[item with {BasePartitions=partitions}]};
                        }
                    }
                    if(partitions==0) { cmd.CommandText=createSnapshot; await cmd.ExecuteNonQueryAsync(ct); }
                    if(postgres && shared==null && item.Semantics.Summary is {} summary)
                    {
                        // Only index a physical summary on its existing calendar bucket.
                        // Never add indexes to an active release or a shared view.
                        if(item.RowsWritten>=10000 && summary.PeriodColumn is {} period && summary.Dimensions.Contains(period))
                        {
                            cmd.CommandText=$"CREATE INDEX ON {quote(release)}.{name} ({quote(period)})";
                            await cmd.ExecuteNonQueryAsync(ct);
                        }
                        cmd.CommandText=$"ANALYZE {quote(release)}.{name}";
                        await cmd.ExecuteNonQueryAsync(ct);
                    }
                    if(postgres && shared==null && item.SnapshotKeys.Length>0)
                    {
                        var keys=string.Join(",",item.SnapshotKeys.Select(quote));
                        cmd.CommandText=$"CREATE UNIQUE INDEX ON {quote(release)}.{name} ({keys})";
                        await cmd.ExecuteNonQueryAsync(ct);
                    }
                }
                var replace = previous?.Tables.Any(t => t.DestinationTable == item.DestinationTable) == true;
                var projection = "*";
                if (replace)
                {
                    var existing = await ColumnsAsync(cmd, quote(servingSchema) + "." + name, ct);
                    var replacement = await ColumnsAsync(cmd, quote(release) + "." + name, ct);
                    if (replacement.Count < existing.Count || existing.Except(replacement).Any())
                        throw new InvalidOperationException($"The replacement changes published column names or types for {item.DestinationTable}.");
                    // Preserve serving view ordinals even if the compiler inserts a SUM before Row_Count.
                    projection = string.Join(", ", existing.Concat(replacement.Except(existing)).Select(c=>quote(c.Name!)));
                }
                var action = replace ? (postgres ? "CREATE OR REPLACE" : "ALTER") : "CREATE";
                cmd.CommandText = $"{action} VIEW {quote(servingSchema)}.{name} AS SELECT {projection} FROM {quote(release)}.{name}";
                // A partitioned parent is writable, unlike the previous materialized snapshot.
                // An empty UNION arm prevents DML via serving views, including quiet aliases.
                if(postgres && publication.Tables.Count==1 && publication.Tables[0].BasePartitions>0 && publication.Tables[0].PatchDepth==0)
                    cmd.CommandText+=$" UNION ALL SELECT {projection} FROM {quote(release)}.{name} WHERE FALSE";
                // SQL Server simple views permit write-through. A UNION projection is read-only
                // and preserves every snapshot row, including legitimate identical transactions.
                if (!postgres) cmd.CommandText += $" UNION ALL SELECT {projection} FROM {quote(release)}.{name} WHERE 1=0";
                await cmd.ExecuteNonQueryAsync(ct);
            }
            string PathAt(string path) => path.StartsWith(stage + ".", StringComparison.Ordinal) ? servingSchema + path[stage.Length..] : path;
            publication = publication with {
                ReleaseSchema = release, SharedSnapshotSchema = shared,
                Tables = publication.Tables.Select(t => t with { DestinationSchema = servingSchema,
                    DestinationCatalog = t.DestinationCatalog is null ? null : t.DestinationCatalog with { Indexes = [], ForeignKeys = [] },
                    Semantics = t.Semantics with { Relationships = t.Semantics.Relationships.Select(r => r with {
                        PublishedTarget = r.PublishedTarget is null ? null : PathAt(r.PublishedTarget),
                        DestinationConstraintName = null, DestinationConstraintState = "Validated logical relationship" }).ToList() } }).ToList(),
                ReferenceChecks = publication.ReferenceChecks.Select(r => r with { Source = PathAt(r.Source), Target = PathAt(r.Target) }).ToList()
            };
        }
        cmd.Parameters.Clear();
        Parameter("id", publication.PublicationId);
        Parameter("model", publication.ModelId);
        Parameter("at", publication.ValidatedAt.ToUniversalTime());
        Parameter("manifest", JsonSerializer.Serialize(publication, Json));
        var activeColumn = ""; var activeValue = "";
        if (servingSchema is not null)
        {
            cmd.CommandText = $"UPDATE {table} SET is_active={(postgres ? "false" : "0")} WHERE is_active={(postgres ? "true" : "1")}";
            await cmd.ExecuteNonQueryAsync(ct);
            activeColumn = ", is_active";
            activeValue = postgres ? ", true" : ", 1";
        }
        cmd.CommandText = $"INSERT INTO {table} (publication_id, model_id, validated_at, manifest{activeColumn}) VALUES (@id,@model,@at,{(postgres ? "CAST(@manifest AS jsonb)" : "@manifest")}{activeValue})";
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return publication;
    }
    private sealed record ColumnSignature(string? Name, string? Type, int? Size, int? Precision, int? Scale);

    private static async Task<List<ColumnSignature>> ColumnsAsync(DbCommand cmd, string path, CancellationToken ct)
    {
        cmd.CommandText = $"SELECT * FROM {path} WHERE 1=0";
        await using var reader = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SchemaOnly, ct);
        return reader.GetColumnSchema().Select(column => new ColumnSignature(column.ColumnName, column.DataTypeName,
            column.ColumnSize, column.NumericPrecision, column.NumericScale)).ToList();
    }

}
