using System.Diagnostics;
using System.Globalization;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Connections;

public sealed record SelfTestStep(string Name, bool Ok, string Detail, TimeSpan Elapsed, bool Skipped = false);

public sealed record SelfTestReport(string Connection, string Connector, IReadOnlyList<SelfTestStep> Steps, IReadOnlyList<string> TablesLeft, double? RowsPerSecond)
{
    public bool Passed => Steps.All(s => s.Ok || s.Skipped);
}

/// <summary>
/// Pilot check for a destination: exercises every load mode the connector offers against the real server, on throw-away
/// tables named df_selftest_*, and reads the results back. Proves the driver, permissions, type mapping (including Arabic
/// text, decimals, dates and NULLs), upsert, history and bulk speed before real pipelines depend on them.
/// Nothing outside the df_selftest_* tables is touched. The tables are left empty at the end (dropping needs DDL rights
/// the load account may not have); the report lists them.
/// </summary>
public sealed class WriteSelfTestService(IConnectionRepository connections, IConnectorRegistry registry, ConnectionAppService connectionService, AccessGuard guard, AuditWriter audit)
{
    public const int MaxBulkRows = 1_000_000;

    public async Task<SelfTestReport> RunAsync(Guid connectionId, int bulkRows = 50_000, string schema = "", CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAllConnections, ct);
        var c = await connections.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        if (!registry.TryGet(c.ConnectorKey, out var connector) || connector is not ITargetConnector target || !connector.Descriptor.Supports(ConnectorCapabilities.Write))
            throw new ValidationException($"{c.Name} is not a connection Daxora ETL can write to.");
        bulkRows = Math.Clamp(bulkRows, 0, MaxBulkRows);
        var ctx = connectionService.BuildContext(c, TimeSpan.FromMinutes(10));
        var caps = connector.Descriptor;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var main = $"df_selftest_{suffix}";
        var hist = $"df_selftest_{suffix}_h";
        var steps = new List<SelfTestStep>();
        var left = new List<string>();
        double? speed = null;

        var cols = new List<TargetColumn>
        {
            new("id", new ColumnType(CanonicalType.Int64), false),
            new("name", ColumnType.Text(100), true),
            new("amount", new ColumnType(CanonicalType.Decimal, null, 18, 2), true),
            new("day", new ColumnType(CanonicalType.Date), true),
            new("at", new ColumnType(CanonicalType.DateTime), true),
            new("active", new ColumnType(CanonicalType.Boolean), true),
        };
        object?[] Row(long id, string? name, decimal? amount, bool? active = true) =>
            [id, name, amount, new DateTime(2026, 1, 15), new DateTime(2026, 1, 15, 13, 45, 30), active];
        var seed = new List<object?[]>
        {
            Row(1, "Dubai Mall", 1234.56m),
            Row(2, "مركز دبي المالي", -0.01m, false),          // Arabic text, a negative decimal
            Row(3, "O'Brien \"quoted\", comma", null, null),     // quotes, comma, NULLs
        };
        TargetTableSpec Spec(string table, WriteMode mode, int batch = 1000) =>
            new(schema, table, cols, mode, true, batch, 300, WriteModes.UsesKey(mode) ? ["id"] : null);

        async Task Step(string name, Func<Task<string>> body, bool skip = false, string why = "")
        {
            if (skip) { steps.Add(new(name, true, why, TimeSpan.Zero, Skipped: true)); return; }
            var sw = Stopwatch.StartNew();
            try { steps.Add(new(name, true, await body(), sw.Elapsed)); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { steps.Add(new(name, false, Short(ex), sw.Elapsed)); }
        }
        bool Failed() => steps.Any(s => !s.Ok);

        async Task<long> Write(TargetTableSpec spec, IReadOnlyList<object?[]> rows)
        {
            await using var w = await target.OpenWriterAsync(ctx, spec, ct);
            await w.PrepareAsync(ct);
            foreach (var chunk in rows.Chunk(Math.Max(1, spec.BatchSize))) await w.WriteBatchAsync(chunk, ct);
            var s = await w.CompleteAsync(ct);
            return s.Inserted + s.Updated;
        }

        var reader = connector as ISourceConnector;
        var canRead = reader is not null && caps.Supports(ConnectorCapabilities.Read) && caps.Supports(ConnectorCapabilities.SchemaDiscovery);
        async Task<List<object?[]>> ReadBack(string table)
        {
            var found = (await connector.DiscoverAsync(ctx, ct)).Objects
                .FirstOrDefault(o => string.Equals(o.Name, table, StringComparison.OrdinalIgnoreCase) || o.Path.EndsWith("." + table, StringComparison.OrdinalIgnoreCase) || o.Path.EndsWith(table + "\"", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"{table} was written but is not visible when listing the database's tables (check the schema and the account's rights).");
            var rows = new List<object?[]>();
            await using var r = await reader!.OpenReaderAsync(ctx, found.Path, ReadOptions.Limit(MaxBulkRows + 10), ct);
            var idIx = r.Columns.Select((col, i) => (col, i)).First(x => x.col.Name.Equals("id", StringComparison.OrdinalIgnoreCase)).i;
            var names = r.Columns.Select(x => x.Name).ToList();
            await foreach (var x in r.ReadAsync(ct)) rows.Add(x);
            lastColumns = names;
            return rows.OrderBy(x => Convert.ToInt64(x[idIx], CultureInfo.InvariantCulture)).ThenBy(x => x.Length).ToList();
        }
        object? Col(object?[] row, string name) => row[lastColumns.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))];

        // 1. Create and load.
        await Step("Create a table and load 3 rows (Recreate)", async () =>
        {
            var n = await Write(Spec(main, WriteMode.Recreate), seed);
            left.Add(main);
            return $"{main}: {n} row(s) written.";
        });

        // 2. Read back and compare types and values.
        await Step("Read the rows back and compare (text, Arabic, decimals, dates, NULLs)", async () =>
        {
            var rows = await ReadBack(main);
            var problems = new List<string>();
            if (rows.Count != 3) problems.Add($"expected 3 rows, found {rows.Count}");
            else
            {
                if (Convert.ToString(Col(rows[1], "name")) != "مركز دبي المالي") problems.Add($"Arabic text came back as '{Col(rows[1], "name")}' (the column needs a Unicode type)");
                if (Convert.ToString(Col(rows[2], "name")) != "O'Brien \"quoted\", comma") problems.Add("quotes or commas were changed");
                if (Dec(Col(rows[0], "amount")) != 1234.56m || Dec(Col(rows[1], "amount")) != -0.01m) problems.Add($"decimals came back as {Col(rows[0], "amount")} and {Col(rows[1], "amount")}");
                if (Col(rows[2], "amount") is not null) problems.Add("a NULL decimal came back with a value");
                if (Day(Col(rows[0], "day")) != new DateTime(2026, 1, 15)) problems.Add($"the date came back as {Col(rows[0], "day")}");
                if (Time(Col(rows[0], "at")) is not { } t || t.Hour != 13 || t.Minute != 45) problems.Add($"the date-time came back as {Col(rows[0], "at")} (time zone or type conversion)");
            }
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("; ", problems) + ".");
            return "3 rows match exactly.";
        }, skip: Failed() || !canRead, why: Failed() ? "Skipped: the table could not be created." : "Skipped: this connector cannot read tables back.");

        // 3. Upsert.
        await Step("Upsert on the key (1 changed row, 1 new row)", async () =>
        {
            await Write(Spec(main, WriteMode.Upsert), [Row(2, "مركز دبي المالي", 99.99m, true), Row(4, "New row", 4m)]);
            if (!canRead) return "Upsert completed (not read back).";
            var rows = await ReadBack(main);
            if (rows.Count != 4) throw new InvalidOperationException($"expected 4 rows after the upsert, found {rows.Count} (duplicates mean the MERGE did not match on the key).");
            if (Dec(Col(rows[1], "amount")) != 99.99m) throw new InvalidOperationException($"row 2 was not updated (amount {Col(rows[1], "amount")}).");
            return "4 rows; row 2 updated, row 4 inserted.";
        }, skip: Failed() || !caps.Supports(ConnectorCapabilities.Upsert), why: Failed() ? "Skipped after an earlier failure." : "Skipped: this connector does not offer upsert.");

        // 4. Append.
        await Step("Append 1 row", async () =>
        {
            await Write(Spec(main, WriteMode.Append), [Row(5, "Appended", 5m)]);
            if (!canRead) return "Append completed (not read back).";
            var n = (await ReadBack(main)).Count;
            if (n != 5) throw new InvalidOperationException($"expected 5 rows, found {n}.");
            return "5 rows.";
        }, skip: Failed(), why: "Skipped after an earlier failure.");

        // 5. History (SCD type 2) on its own table.
        await Step("History (SCD 2): change 1 row, keep the old version", async () =>
        {
            await Write(Spec(hist, WriteMode.History), seed.Take(2).ToList());
            left.Add(hist);
            await Write(Spec(hist, WriteMode.History), [Row(1, "Dubai Mall", 1234.56m), Row(2, "مركز دبي المالي", 500m, false)]);
            if (!canRead) return "History loads completed (not read back).";
            var rows = await ReadBack(hist);
            var current = rows.Count(r => Convert.ToBoolean(Col(r, WriteModes.IsCurrent), CultureInfo.InvariantCulture));
            if (rows.Count != 3 || current != 2) throw new InvalidOperationException($"expected 3 versions with 2 current, found {rows.Count} with {current} current.");
            return "3 versions, 2 current: the changed row was closed and a new version inserted; the unchanged row was left alone.";
        }, skip: Failed() || !caps.Supports(ConnectorCapabilities.History), why: Failed() ? "Skipped after an earlier failure." : "Skipped: this connector does not keep history.");

        // 6. Bulk speed.
        await Step($"Bulk load {bulkRows:N0} rows (Replace)", async () =>
        {
            var rows = Enumerable.Range(1, bulkRows).Select(i => Row(i, $"Customer {i}", i * 1.25m, i % 2 == 0)).ToList();
            var sw = Stopwatch.StartNew();
            await Write(Spec(main, WriteMode.Replace, 5000), rows);
            speed = bulkRows / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            if (canRead)
            {
                var n = (await ReadBack(main)).Count;
                if (n != bulkRows) throw new InvalidOperationException($"wrote {bulkRows:N0} rows but found {n:N0}.");
            }
            return $"{bulkRows:N0} rows in {sw.Elapsed.TotalSeconds:N1} s ({speed:N0} rows/s, including the read-back check).";
        }, skip: Failed() || bulkRows == 0, why: bulkRows == 0 ? "Skipped (0 rows requested)." : "Skipped after an earlier failure.");

        // 7. Leave the test tables empty.
        await Step("Empty the test tables", async () =>
        {
            foreach (var t in left.Distinct()) await Write(Spec(t, t == hist ? WriteMode.Recreate : WriteMode.Replace), []);
            return $"Emptied {string.Join(", ", left.Distinct())}.";
        }, skip: left.Count == 0, why: "Nothing to clean up.");

        var report = new SelfTestReport(c.Name, caps.DisplayName, steps, left.Distinct().ToList(), speed);
        await audit.WriteAsync(user.UserName, "connection.selftest", c.Name, $"{(report.Passed ? "passed" : "FAILED")}: " + string.Join("; ", steps.Select(s => $"{s.Name}={(s.Skipped ? "skipped" : s.Ok ? "ok" : "failed")}")), report.Passed, ct);
        return report;
    }

    private List<string> lastColumns = [];

    private static decimal? Dec(object? v) => v is null ? null : Convert.ToDecimal(v, CultureInfo.InvariantCulture);
    private static DateTime? Day(object? v) => v switch { DateTime d => d.Date, DateTimeOffset o => o.Date, DateOnly d => d.ToDateTime(TimeOnly.MinValue), string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.Date, _ => null };
    private static DateTime? Time(object? v) => v switch { DateTime d => d, DateTimeOffset o => o.DateTime, string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d, _ => null };
    private static string Short(Exception ex) { var m = ex.GetBaseException().Message; return m.Length > 600 ? m[..600] + "…" : m; }
}
