using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;
using DuckDB.NET.Data;

var directory = Path.GetFullPath(args.FirstOrDefault() ?? Path.GetTempPath());
Directory.CreateDirectory(directory);
var results = new List<object>();
foreach (var size in new[] { 24, 10_000, 250_000 })
{
    using var db = new DuckDBConnection("Data Source=:memory:");
    db.Open();
    using var command = db.CreateCommand();
    void Execute(string sql) { command.CommandText = sql; command.ExecuteNonQuery(); }
    Execute("SET threads=2");
    Execute("SET memory_limit='64MB'");
    Execute($"create table ledger as select i, case when i%13=0 then null else i%17 end bucket, cast((i%201-100)*0.01 as decimal(18,2)) amount from range({size}) t(i)");
    var timer = Stopwatch.StartNew();
    command.CommandText = "select bucket,count(*),sum(amount) from ledger group by bucket";
    var actual = new Dictionary<long, (long, decimal)>();
    using (var reader = command.ExecuteReader())
        while (reader.Read())
            actual.Add(reader.IsDBNull(0) ? -1 : reader.GetInt64(0), (reader.GetInt64(1), reader.GetDecimal(2)));
    var duckMs = timer.Elapsed.TotalMilliseconds;
    var input = new List<FlowColumn>
    {
        new("Bucket", new(CanonicalType.Int64), true, [], []),
        new("Amount", new(CanonicalType.Decimal,null,18,2), false, [], [])
    };
    var group = new StepDefinition
    {
        Kind = StepKind.Aggregate,
        Columns = ["Bucket"],
        Aggregates = [new("Rows", AggregateFunction.Count, null), new("Total", AggregateFunction.Sum, "Amount")]
    };
    var engine = new StepEngine(input, [group], new UnusedReader(), new EvalContext());
    timer.Restart();
    var groups = 0;
    await foreach (var row in engine.Run(Input(size), r => throw new InvalidOperationException(r.ToString()), default))
    {
        var key = row[0] is null ? -1L : Convert.ToInt64(row[0]);
        if (actual[key] != (Convert.ToInt64(row[1]), Convert.ToDecimal(row[2])))
            throw new InvalidOperationException($"Group mismatch at {key}.");
        groups++;
    }
    var runtimeMs = timer.Elapsed.TotalMilliseconds;
    if (groups != actual.Count || actual.Values.Sum(v => v.Item1) != size) throw new InvalidOperationException("Grain mismatch");
    var parquet = Path.GetTempFileName();
    try
    {
        var path = parquet.Replace("'", "''");
        Execute($"copy ledger to '{path}' (format parquet)");
        command.CommandText = $"select count(*) from ( (select * from ledger except all select * from read_parquet('{path}')) union all (select * from read_parquet('{path}') except all select * from ledger) )";
        if (Convert.ToInt64(command.ExecuteScalar()) != 0) throw new InvalidOperationException("Parquet parity failed.");
        results.Add(new
        {
            Rows = size,
            Groups = groups,
            DuckDbGroupMs = duckMs,
            RuntimeGroupMs = runtimeMs,
            ParquetBytes = new FileInfo(parquet).Length,
            ProcessPeakBytes = Process.GetCurrentProcess().PeakWorkingSet64,
            ParquetDifferences = 0
        });
    }
    finally { File.Delete(parquet); }
}
File.WriteAllText(Path.Combine(directory, "comparison.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
if (args.Contains("--pressure", StringComparer.Ordinal))
{
    // Independent readers of the same on-disk database share a fixed native memory budget.
    var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "daxora-duck-" + Guid.NewGuid().ToString("N")));
    try
    {
        var connectionString = new DuckDBConnectionStringBuilder { DataSource = Path.Combine(scratch.FullName, "comparison.db") }.ConnectionString;
        using var writer = new DuckDBConnection(connectionString);
        writer.Open();
        using var setup = writer.CreateCommand();
        setup.CommandText = "SET threads=2; SET memory_limit='64MB'; CREATE TABLE ledger AS SELECT i, i%97 region, i%71 channel, cast((i%201-100)*0.01 as decimal(18,2)) amount FROM range(3500000) t(i)";
        setup.ExecuteNonQuery();
        var sorted = Path.Combine(scratch.FullName, "sorted.parquet").Replace("'", "''");
        var profile = Path.Combine(scratch.FullName, "profile.json").Replace("'", "''");
        var started = Stopwatch.StartNew();
        setup.CommandText = $"SET profiling_mode='standard'; SET enable_profiling='json'; SET profiling_output='{profile}'; COPY (SELECT * FROM ledger ORDER BY amount, channel, region, i) TO '{sorted}' (FORMAT PARQUET)";
        setup.ExecuteNonQuery();
        var sortedMs = started.ElapsedMilliseconds;
        setup.CommandText = "PRAGMA disable_profiling";
        setup.ExecuteNonQuery();
        using var metrics = JsonDocument.Parse(File.ReadAllText(profile));
        var systemMetrics = metrics.RootElement.GetProperty("system");
        var peakBufferBytes = systemMetrics.GetProperty("peak_buffer_memory").GetInt64();
        var spillBytes = systemMetrics.GetProperty("peak_temp_dir_size").GetInt64();
        async Task<(long Rows, int DistinctKeys, decimal Total)> Audit(bool parquet)
        {
            return await Task.Run(() =>
            {
                using var connection = new DuckDBConnection(connectionString);
                connection.Open();
                using var comparison = connection.CreateCommand();
                var source = parquet ? $"read_parquet('{sorted}')" : "ledger";
                comparison.CommandText = $"SELECT count(*), count(DISTINCT (f.region,f.channel)),sum(f.amount) FROM {source} f JOIN range(97) d(id) ON f.region=d.id";
                using var reader = comparison.ExecuteReader();
                reader.Read();
                return (reader.GetInt64(0), Convert.ToInt32(reader.GetValue(1)), reader.GetDecimal(2));
            });
        }
        started.Restart();
        var audits = await Task.WhenAll(Audit(false), Audit(true));
        var concurrentMs = started.ElapsedMilliseconds;
        decimal expected = 0;
        for (int i = 0; i < 3500000; i++) expected += (i % 201 - 100) * 0.01m;
        if (audits.Any(a => a != (3500000, 97 * 71, expected))) throw new InvalidOperationException("Concurrent join totals or composite counts differ");
        File.WriteAllText(Path.Combine(directory, "pressure.json"), JsonSerializer.Serialize(new
        {
            Rows = audits[0].Rows,
            CompositeGroups = audits[0].DistinctKeys,
            ExpectedAmount = expected,
            VerifiedAmount = audits[0].Total,
            PeakNativeBufferBytes = peakBufferBytes,
            PeakSpillBytes = spillBytes,
            SortedParquetMs = sortedMs,
            ConcurrentReads = 2,
            ConcurrentMs = concurrentMs
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    finally { scratch.Delete(true); }
}
static async IAsyncEnumerable<object?[]> Input(int size)
{
    await Task.CompletedTask;
    for (int i = 0; i < size; i++) yield return [i % 13 == 0 ? null : (long?)(i % 17), (i % 201 - 100) * 0.01m];
}
sealed class UnusedReader : IOtherSourceReader
{
    public IAsyncEnumerable<object?[]> ReadAsync(OtherSource source, IReadOnlyList<ForeignColumn> columns, CancellationToken ct)
        => throw new NotSupportedException();
}
