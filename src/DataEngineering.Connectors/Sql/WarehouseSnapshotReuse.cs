using System.Data.Common;
using DataEngineering.Domain;
using Npgsql;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    // Tiny releases cost less to materialize. Cap the optional equality check; larger
    // datasets still publish via the ordinary independent snapshot path.
    private const int MinimumRowsForReuse = 10_000;
    private const long MaximumComparisonStorage = 128L * 1024 * 1024;

    private static async Task<string?> VerifiedBackingSnapshotAsync(DbCommand cmd, string stage,
        PublishedWarehouse? previous, PublishedWarehouse next, Func<string,string> quote, CancellationToken ct)
    {
        if (previous?.ReleaseSchema is null || next.PreviousPublicationId != previous.PublicationId ||
            previous.ModelId != next.ModelId || next.Tables.Sum(t => t.RowsWritten) < MinimumRowsForReuse)
            return null;
        var backing = previous.SharedSnapshotSchema ?? previous.ReleaseSchema;
        if (!backing.StartsWith("dx_release_", StringComparison.Ordinal) ||
            !Guid.TryParseExact(backing["dx_release_".Length..], "N", out _)) return null;
        var prior = previous.Tables.ToDictionary(t => t.DestinationTable, StringComparer.Ordinal);
        if (prior.Count != next.Tables.Count || next.Tables.Any(t => !prior.TryGetValue(t.DestinationTable, out var old) ||
            old.RowsWritten != t.RowsWritten)) return null;

        var transaction = cmd.Transaction!;
        const string savepoint = "daxora_snapshot_compare";
        await transaction.SaveAsync(savepoint, ct);
        var timeout = cmd.CommandTimeout;
        var releaseSavepoint = true;
        try
        {
            cmd.CommandTimeout = Math.Min(timeout > 0 ? timeout : 10, 10);
            long bytes = 0;
            foreach (var table in next.Tables.OrderBy(t => t.DestinationTable, StringComparer.Ordinal))
            {
                var name = quote(table.DestinationTable);
                var physical = quote(backing) + "." + name;
                var staged = quote(stage) + "." + name;
                cmd.Parameters.Clear();
                SetParameter(cmd, "backing", physical);
                // A regular user table, foreign table, mutable view, custom extension type or
                // missing native binary serializer is ineligible for shared storage.
                cmd.CommandText = """
                    SELECT pg_total_relation_size(c.oid) FROM pg_class c
                    WHERE c.oid=to_regclass(@backing) AND c.relkind='m'
                    AND NOT EXISTS (SELECT FROM pg_attribute a JOIN pg_type t ON t.oid=a.atttypid
                        WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped
                          AND (t.oid>=16384 OR t.typsend::oid=0))
                    """;
                if (await cmd.ExecuteScalarAsync(ct) is not long size || (bytes += size) > MaximumComparisonStorage)
                    return null;
                cmd.Parameters.Clear();
                var priorColumns = await ColumnsAsync(cmd, physical, ct);
                if (!(await ColumnsAsync(cmd, staged, ct)).SequenceEqual(priorColumns)) return null;
                cmd.Parameters.Clear();
                SetParameter(cmd, "rows", table.RowsWritten);
                // Identical row counts and bag containment prove equality. record_send includes
                // binary type identities, nulls and exact values. EXCEPT ALL preserves duplicates.
                cmd.CommandText = $"""
                    SELECT (SELECT count(*) FROM {physical})=@rows AND NOT EXISTS(
                        SELECT pg_catalog.record_send(s) FROM {staged} s
                        EXCEPT ALL
                        SELECT pg_catalog.record_send(p) FROM {physical} p)
                    """;
                if (await cmd.ExecuteScalarAsync(ct) is not true) return null;
            }
            return backing;
        }
        catch (PostgresException ex) when (ex.SqlState is "57014" or "42883" && !ct.IsCancellationRequested)
        {
            // Comparison is optional; cancellation of the publication itself still propagates.
            await transaction.RollbackAsync(savepoint, ct);
            return null;
        }
        catch
        {
            // Preserve a real database or caller cancellation error; its transaction is being abandoned.
            releaseSavepoint = false;
            throw;
        }
        finally
        {
            cmd.Parameters.Clear();
            cmd.CommandTimeout = timeout;
            if (releaseSavepoint && !ct.IsCancellationRequested) await transaction.ReleaseAsync(savepoint, ct);
        }
    }
}
