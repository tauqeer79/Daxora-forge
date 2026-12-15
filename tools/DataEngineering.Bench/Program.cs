// Daxora benchmark: runs real pipelines through the agent engine (RunExecutor) against real databases and records what happened.
//
//   dotnet run -c Release --project tools/DataEngineering.Bench -- --rows 1000000 --scenarios all --out bench-results
//
// Databases come from the same variables as the live tests:
//   SQLSERVER_TEST_PASSWORD (sa), SQLSERVER_TEST_HOST, SQLSERVER_TEST_PORT
//   ORACLE_TEST_PASSWORD, ORACLE_TEST_USER (daxora), ORACLE_TEST_HOST, ORACLE_TEST_SERVICE (FREEPDB1)
// A scenario whose database is not configured is reported as "not run", never estimated.
// Every result line is measured: wall time, rows, peak memory of this process, CPU, and bytes the target database wrote.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Security;
using DataEngineering.Domain;
using DataEngineering.Infrastructure;
using DataEngineering.Infrastructure.Storage;
using DataEngineering.Intelligence;
using DataEngineering.Tools;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

var argv = args.ToList();
string Arg(string name, string fallback) { var i = argv.IndexOf("--" + name); return i >= 0 && i + 1 < argv.Count ? argv[i + 1] : fallback; }
var rows = long.Parse(Arg("rows", "1000000"));
var wanted = Arg("scenarios", "all").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
var outDir = Path.GetFullPath(Arg("out", "bench-results"));
var keep = argv.Contains("--keep");
// --drop-outputs: each scenario's output table is dropped after it is measured, so large sizes fit on a small disk.
var dropOutputs = argv.Contains("--drop-outputs");
Directory.CreateDirectory(outDir);
bool Want(string s) => wanted.Contains("all") || wanted.Contains(s);

var sqlPw = Environment.GetEnvironmentVariable("SQLSERVER_TEST_PASSWORD");
var sqlHost = Environment.GetEnvironmentVariable("SQLSERVER_TEST_HOST") ?? "localhost";
var sqlPort = Environment.GetEnvironmentVariable("SQLSERVER_TEST_PORT") ?? "1433";
string SqlCs(string db) => $"Data Source={sqlHost},{sqlPort};Initial Catalog={db};User ID=sa;Password={sqlPw};TrustServerCertificate=True;Encrypt=True;Connect Timeout=30";
var oraPw = Environment.GetEnvironmentVariable("ORACLE_TEST_PASSWORD");
var oraUser = Environment.GetEnvironmentVariable("ORACLE_TEST_USER") ?? "daxora";
var oraHost = Environment.GetEnvironmentVariable("ORACLE_TEST_HOST") ?? "localhost";
var oraService = Environment.GetEnvironmentVariable("ORACLE_TEST_SERVICE") ?? "FREEPDB1";
var oraCs = $"User Id={oraUser};Password={oraPw};Data Source={oraHost}:1521/{oraService};Connection Timeout=60";

var results = new List<BenchResult>();
var label = rows >= 1_000_000 && rows % 1_000_000 == 0 ? $"{rows / 1_000_000}M" : rows % 1000 == 0 ? $"{rows / 1000}k" : rows.ToString();
var dataRoot = Path.Combine(Path.GetTempPath(), "de-bench", Guid.NewGuid().ToString("N"));
var services = Bench.Services(dataRoot, out var accessor);
var sp = services.CreateScope().ServiceProvider;
var admin = await sp.GetRequiredService<AuthService>().CreateInitialAdministratorAsync(new NewUserInput { UserName = "perf-admin", Password = "Xq7-Runner-Pass-91" });
accessor.UserId = admin.Id;
var reg = await sp.GetRequiredService<AgentAppService>().RegisterAsync("bench-agent");
using var agent = new InProcessAgent(services, reg.Token);
var connections = sp.GetRequiredService<ConnectionAppService>();
var pipelines = sp.GetRequiredService<PipelineAppService>();
Console.WriteLine($"Daxora benchmark · {label} rows · {Environment.ProcessorCount} CPU · {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1 << 30)} GB available to .NET · {RuntimeInfo()}");

var db = "daxora_bench_" + label.ToLowerInvariant().Replace(",", "");
ConnectionView? sqlConn = null;
if (sqlPw is { Length: > 0 })
{
    await Bench.Exec(SqlCs("master"), $"IF DB_ID('{db}') IS NOT NULL BEGIN ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}]; END");
    await Bench.Exec(SqlCs("master"), $"CREATE DATABASE [{db}]; ALTER DATABASE [{db}] SET RECOVERY SIMPLE;");
    var input = new ConnectionInput { Name = "Bench SQL Server", ConnectorKey = "sqlserver", Role = ConnectionRole.Both, NewSecret = sqlPw };
    input.Settings["host"] = sqlHost; input.Settings["port"] = sqlPort; input.Settings["database"] = db; input.Settings["username"] = "sa"; input.Settings["trustServerCertificate"] = "true";
    sqlConn = await connections.SaveAsync(input);
    // Seeding sorts into the clustered key in tempdb: lift the cap a previous run left (see below) while it runs.
    await TempdbCap(null);
    var sw = Stopwatch.StartNew();
    await Bench.Exec(SqlCs(db), Bench.SeedSql(rows));
    Console.WriteLine($"  seeded SQL Server source: {rows:N0} sales rows, 100,000 customers in {sw.Elapsed.TotalSeconds:N1} s");
}

// Disk guard: a scenario runs only when the free disk covers its estimated need (a multiple of the measured source size)
// plus a 3 GB margin; while anything runs, a watchdog stops the benchmark if free space falls under 2 GB.
static string[] TempdbFiles() => ["tempdev", "tempdev2", "tempdev3", "tempdev4", "templog"];
static long FreeBytes() => new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!).AvailableFreeSpace;
long sourceBytes = 0;
if (sqlConn is not null)
    sourceBytes = Convert.ToInt64(await Bench.Scalar(SqlCs(db), "SELECT SUM(reserved_page_count) * 8192 FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('dbo.Sales')"));
const long Margin = 3L << 30;
// The staged MERGE behind Upsert and Change Tracking sorts in tempdb, which the multiples above cannot see: at 50M rows it grew
// tempdb by about 4x the source (measured, 2026-10-16). Cap tempdb's files so a scenario that outgrows the disk fails in SQL Server
// instead of filling the host. The cap stays on the test server.
if (sqlConn is not null)
{
    foreach (var f in TempdbFiles())
        try { await Bench.Exec(SqlCs("tempdb"), $"IF EXISTS (SELECT 1 FROM sys.database_files WHERE name = '{f}') DBCC SHRINKFILE ({f}, 64) WITH NO_INFOMSGS"); }
        catch (Exception e) { Console.WriteLine($"  tempdb file {f} not shrunk: {e.Message}"); }
    var perFileMb = Math.Clamp((FreeBytes() - (4L << 30)) / 5 / 1048576, 256, 2048);
    await TempdbCap(perFileMb);
    Console.WriteLine($"  tempdb files capped at {perFileMb:N0} MB each");
}
async Task TempdbCap(long? perFileMb)
{
    foreach (var f in TempdbFiles())
        try { await Bench.Exec(SqlCs("master"), $"IF EXISTS (SELECT 1 FROM tempdb.sys.database_files WHERE name = '{f}') ALTER DATABASE tempdb MODIFY FILE (NAME = {f}, MAXSIZE = {(perFileMb is { } mb ? mb + "MB" : "UNLIMITED")})"); }
        catch (Exception e) { Console.WriteLine($"  tempdb cap on {f} not changed: {e.Message}"); }
}
_ = Task.Run(async () =>
{
    while (true)
    {
        if (FreeBytes() < (2L << 30))
        {
            Console.WriteLine($"  !! free disk fell to {FreeBytes() / 1048576.0:N0} MB: benchmark stopped to protect the database host");
            Environment.Exit(3);
        }
        await Task.Delay(2000);
    }
});
bool Room(string scenario, string description, double sourceMultiple)
{
    var need = (long)(sourceBytes * sourceMultiple) + Margin;
    if (FreeBytes() >= need) return true;
    NotRun(scenario, description, $"disk: {FreeBytes() / 1073741824.0:N1} GB free, needs about {sourceBytes * sourceMultiple / 1073741824.0:N1} GB plus a 3 GB margin");
    return false;
}

async Task DropOutput(string table)
{
    if (dropOutputs && sqlConn is not null) await Bench.Exec(SqlCs(db), $"DROP TABLE IF EXISTS dbo.{table}");
}

async Task<List<ColumnMapping>> Cols(Guid conn, string obj, params string[] keys)
{
    var m = (await pipelines.SuggestColumnsAsync(conn, obj)).Select(c => c.Mapping).ToList();
    foreach (var c in m) c.IsKey = keys.Contains(c.SourceName, StringComparer.OrdinalIgnoreCase);
    return m;
}

async Task<BenchResult> Measure(string scenario, string description, Func<Task<RunDetail>> run, string? targetDb, string? note = null)
{
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    var proc = Process.GetCurrentProcess();
    var cpu0 = proc.TotalProcessorTime;
    var baseMem = proc.WorkingSet64;
    long peak = baseMem;
    using var stop = new CancellationTokenSource();
    var sampler = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            proc.Refresh();
            peak = Math.Max(peak, proc.WorkingSet64);
            try { await Task.Delay(100, stop.Token); } catch (OperationCanceledException) { }
        }
    });
    var written0 = targetDb is null ? 0 : await Bench.BytesWrittenAsync(SqlCs(targetDb));
    var sw = Stopwatch.StartNew();
    RunDetail detail;
    string? error = null;
    try { detail = await run(); }
    catch (Exception ex) { detail = null!; error = ex.Message; }
    sw.Stop();
    stop.Cancel(); await sampler;
    proc.Refresh();
    var cpu = (proc.TotalProcessorTime - cpu0).TotalSeconds;
    var written = targetDb is null ? 0 : await Bench.BytesWrittenAsync(SqlCs(targetDb)) - written0;
    var r = detail?.Run;
    var result = new BenchResult(scenario, description, rows, r?.Status.ToString() ?? "Error", error ?? (r?.Status == RunStatus.Succeeded ? null : r?.Error),
        Math.Round(sw.Elapsed.TotalSeconds, 2), r?.RowsRead ?? 0, r?.RowsWritten ?? 0, r?.RowsRejected ?? 0,
        Math.Round((r?.RowsRead ?? 0) / Math.Max(sw.Elapsed.TotalSeconds, 0.001)),
        Math.Round(peak / 1048576.0), Math.Round((peak - baseMem) / 1048576.0), Math.Round(cpu / sw.Elapsed.TotalSeconds / Environment.ProcessorCount * 100, 1),
        Math.Round(written / 1048576.0, 1), note, detail?.Log.Where(l => l.Message.StartsWith("Step ") || l.Message.Contains("pushed down") || l.Message.Contains("inside the database")).Select(l => l.Message).ToList() ?? [], r?.Metrics?.Stages);
    results.Add(result);
    Console.WriteLine($"  {scenario,-22} {result.Status,-9} {result.Seconds,8:N1} s  {result.RowsRead,12:N0} read  {result.RowsPerSecond,10:N0} rows/s  peak {result.PeakMemoryMb,6:N0} MB  CPU {result.CpuPercent,5:N1}%  target wrote {result.TargetWrittenMb,8:N1} MB{(result.Error is null ? "" : "  " + result.Error)}");
    foreach (var st in r?.Metrics?.Stages ?? []) Console.WriteLine($"      {st.Seconds,7:N2} s  {st.Kind,-8} {st.Location,-20} {st.Name} ({st.RowsIn:N0} in, {st.RowsOut:N0} out{(st.HeldRows > 0 ? $", held {st.HeldRows:N0}" : "")})");
    await File.WriteAllTextAsync(Path.Combine(outDir, $"results-{label}.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    return result;
}

BenchResult NotRun(string scenario, string description, string why)
{
    var r = new BenchResult(scenario, description, rows, "Not run", why, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, []);
    results.Add(r);
    Console.WriteLine($"  {scenario,-22} not run: {why}");
    return r;
}

// ---- warm-up (not reported): loads the engine's code once so the first scenario is not charged for start-up
if (sqlConn is not null)
{
    await Bench.Exec(SqlCs(db), "SELECT TOP (10000) * INTO dbo.WarmUp FROM dbo.Sales");
    var w = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Warm-up", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.WarmUp" }, Columns = await Cols(sqlConn.Id, "dbo.WarmUp"),
        Steps = [new() { Kind = StepKind.Filter, Name = "x", Expression = "[Amount] > 1" }], Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "WarmUpOut", Reconcile = false } })).Pipeline;
    await agent.RunAsync(w.Id);
}

// ---- 1. CSV file → SQL Server (bulk copy)
if (Want("csv-sql") && Room("csv-sql", "CSV file → SQL Server", 2.3))
{
    if (sqlConn is null) NotRun("csv-sql", "CSV file → SQL Server", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var file = Path.Combine(dataRoot, "sales.csv");
        var sw = Stopwatch.StartNew();
        Bench.WriteCsv(file, rows);
        Console.WriteLine($"  wrote {new FileInfo(file).Length / 1048576.0:N0} MB CSV in {sw.Elapsed.TotalSeconds:N1} s");
        ConnectionView csv;
        await using (var fs = File.OpenRead(file))
        {
            var stored = await connections.UploadAsync("csv", fs, "sales.csv");
            var ci = new ConnectionInput { Name = "Bench CSV", ConnectorKey = "csv", Role = ConnectionRole.Source };
            ci.Settings["file"] = stored.Token; ci.Settings["originalName"] = "sales.csv";
            csv = await connections.SaveAsync(ci);
        }
        File.Delete(file);
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench CSV to SQL", Source = new() { ConnectionId = csv.Id, ObjectPath = "sales.csv" }, Columns = await Cols(csv.Id, "sales.csv"),
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "CsvSales", Reconcile = false } })).Pipeline;
        await Measure("csv-sql", "CSV file → SQL Server (Replace, SqlBulkCopy)", () => agent.RunAsync(p.Id), db);
        await DropOutput("CsvSales");
        if (dropOutputs) foreach (var up in Directory.EnumerateFiles(dataRoot, "*.csv", SearchOption.AllDirectories)) File.Delete(up);
    }
}

// ---- 2. SQL Server → SQL Server
if (Want("sql-sql"))  // each of the three is gated on its own: the filtered output is small, so it fits where a full copy does not
{
    if (sqlConn is null) NotRun("sql-sql", "SQL Server → SQL Server", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        if (Room("sql-sql", "SQL Server → SQL Server through the agent (Replace)", 1.3))
        {
            var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench SQL to SQL", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
                Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesCopy", Reconcile = false } })).Pipeline;
            await Measure("sql-sql", "SQL Server → SQL Server through the agent (Replace)", () => agent.RunAsync(p.Id), db);
            await DropOutput("SalesCopy");
        }
        if (Room("sql-sql-filter", "SQL Server → SQL Server, selective filter pushed to the source", 0.1))
        {
            var f = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench SQL filter", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
                Steps = [new() { Kind = StepKind.Filter, Name = "Dubai 2025", Expression = "[Region] = 'Dubai' AND [Amount] > 900" }],
                Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesFiltered", Reconcile = false } })).Pipeline;
            await Measure("sql-sql-filter", "SQL Server → SQL Server, selective filter pushed to the source", () => agent.RunAsync(f.Id), db);
            await DropOutput("SalesFiltered");
        }
        if (Room("sql-sql-indb", "SQL Server → same SQL Server, run inside the database (INSERT…SELECT)", 1.2))
        {
            var d = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench in database", RunInDatabase = true, Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
                Steps = [new() { Kind = StepKind.Filter, Name = "Paid", Expression = "[Amount] > 100" }],
                Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesInDb", Reconcile = false } })).Pipeline;
            await Measure("sql-sql-indb", "SQL Server → same SQL Server, run inside the database (INSERT…SELECT)", () => agent.RunAsync(d.Id), db);
            await DropOutput("SalesInDb");
        }
    }
}

// ---- 3. Oracle → SQL Server
if (Want("oracle-sql") && Room("oracle-sql", "Oracle → SQL Server", 2.6))
{
    if (sqlConn is null || oraPw is null) NotRun("oracle-sql", "Oracle → SQL Server", "ORACLE_TEST_PASSWORD or SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var sw = Stopwatch.StartNew();
        await Bench.SeedOracleAsync(oraCs, rows);
        Console.WriteLine($"  seeded Oracle source: {rows:N0} rows in {sw.Elapsed.TotalSeconds:N1} s");
        var oi = new ConnectionInput { Name = "Bench Oracle", ConnectorKey = "oracle", Role = ConnectionRole.Source, NewSecret = oraPw };
        oi.Settings["host"] = oraHost; oi.Settings["port"] = "1521"; oi.Settings["database"] = oraService; oi.Settings["username"] = oraUser;
        var ora = await connections.SaveAsync(oi);
        var obj = oraUser.ToUpperInvariant() + ".BENCH_SALES";
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench Oracle to SQL", Source = new() { ConnectionId = ora.Id, ObjectPath = obj }, Columns = await Cols(ora.Id, obj),
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "OracleSales", Reconcile = false } })).Pipeline;
        await Measure("oracle-sql", "Oracle → SQL Server (Replace)", () => agent.RunAsync(p.Id), db);
        await DropOutput("OracleSales");
        if (!keep) await Bench.OraExec(oraCs, "DROP TABLE BENCH_SALES PURGE");
    }
}

// ---- 4. Join and aggregate
if (Want("join-agg") && Room("join-agg", "Join and aggregate", 0.1))
{
    if (sqlConn is null) NotRun("join-agg", "Join + monthly aggregate", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var other = new OtherSource { ConnectionId = sqlConn.Id, ConnectorKey = "sqlserver", ConnectionName = sqlConn.Name, ObjectPath = "dbo.Customers",
            Columns = [new("CustomerId", new(CanonicalType.Int32)), new("Segment", ColumnType.Text(20))] };
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench join aggregate", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
            Steps =
            [
                new() { Kind = StepKind.Lookup, Name = "Customer segment", Other = other, JoinType = JoinType.Left, Keys = [new("CustomerId", "CustomerId")], BringColumns = [new("Segment", ColumnType.Text(20))] },
                new() { Kind = StepKind.Derive, Name = "Month", OutputColumn = "Month", Expression = "DATE_TRUNC('month', [OrderDate])" },
                new() { Kind = StepKind.Aggregate, Name = "Monthly by region and segment", Columns = ["Month", "Region", "Segment"],
                    Aggregates = [new("Revenue", AggregateFunction.Sum, "Amount"), new("Orders", AggregateFunction.Count, null)] },
            ],
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "MonthlySales", Reconcile = false } })).Pipeline;
        await Measure("join-agg", "SQL Server sales ⋈ 100k customers → monthly aggregate", () => agent.RunAsync(p.Id), db);
        await DropOutput("MonthlySales");
    }
}

// ---- 5. Incremental upsert (1% changed)
if (Want("upsert") && Room("upsert", "Incremental upsert", 6.6))
{
    if (sqlConn is null) NotRun("upsert-incremental", "Incremental upsert", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench incremental", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales", "Id"),
            LoadMode = LoadMode.Incremental, WatermarkColumn = "Modified",
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesUpsert", WriteMode = WriteMode.Upsert, KeyColumns = ["Id"], Reconcile = false } })).Pipeline;
        await Measure("upsert-initial", "Incremental upsert: first full load (MERGE)", () => agent.RunAsync(p.Id), db);
        await Bench.Exec(SqlCs(db), $"UPDATE dbo.Sales SET Amount = Amount + 1, Modified = DATEADD(day, 1, SYSUTCDATETIME()) WHERE Id % 100 = 0");
        await Measure("upsert-incremental", "Incremental upsert: 1% of rows changed (watermark pushed to the source)", () => agent.RunAsync(p.Id), db, $"{rows / 100:N0} changed rows");
        await DropOutput("SalesUpsert");
    }
}

// ---- 6. CDC (SQL Server Change Tracking)
if (Want("cdc") && Room("cdc", "Change Tracking", 5.6))
{
    if (sqlConn is null) NotRun("cdc-sync", "Change Tracking sync", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        await Bench.Exec(SqlCs("master"), $"ALTER DATABASE [{db}] SET CHANGE_TRACKING = ON (CHANGE_RETENTION = 2 DAYS, AUTO_CLEANUP = ON)");
        await Bench.Exec(SqlCs(db), "ALTER TABLE dbo.Sales ENABLE CHANGE_TRACKING");
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench change tracking", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales", "Id"),
            LoadMode = LoadMode.ChangeTracking,
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesCt", WriteMode = WriteMode.Upsert, KeyColumns = ["Id"], Reconcile = false } })).Pipeline;
        await Measure("cdc-initial", "Change Tracking: initial full read", () => agent.RunAsync(p.Id), db);
        await Bench.Exec(SqlCs(db), "UPDATE dbo.Sales SET Amount = Amount + 2 WHERE Id % 200 = 1; DELETE FROM dbo.Sales WHERE Id % 1000 = 7;");
        await Measure("cdc-sync", "Change Tracking: 0.5% updated + 0.1% deleted", () => agent.RunAsync(p.Id), db, "net changes only, deletes applied by key");
        await DropOutput("SalesCt");
    }
}

// ---- 7. Several pipelines at once
if (Want("concurrent") && Room("concurrent", "4 pipelines at once", 1.3))
{
    if (sqlConn is null) NotRun("concurrent-4", "4 pipelines at once", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            var part = new PipelineDefinition { Name = $"Bench parallel {i + 1}", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
                Steps = [new() { Kind = StepKind.Filter, Name = "Quarter", Expression = $"[Id] % 4 = {i}" }],
                Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = $"SalesPart{i + 1}", Reconcile = false } };
            ids.Add((await pipelines.SaveAsync(part)).Pipeline.Id);
        }
        await Measure("concurrent-4", "4 pipelines at once on one agent (each a quarter of the rows)", async () =>
        {
            var runSvc = services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>();
            var queued = new List<Guid>();
            foreach (var id in ids) queued.Add((await runSvc.RunNowAsync(id)).Run.Id);
            await agent.DrainParallelAsync(4);
            var all = new List<RunDetail>();
            foreach (var q in queued) all.Add(await runSvc.GetAsync(q));
            var first = all[0];
            first.Run.RowsRead = all.Sum(x => x.Run.RowsRead); first.Run.RowsWritten = all.Sum(x => x.Run.RowsWritten);
            if (all.Any(x => x.Run.Status != RunStatus.Succeeded)) { first.Run.Status = RunStatus.Failed; first.Run.Error = string.Join("; ", all.Select(x => x.Run.Error).Where(e => e.Length > 0)); }
            return first;
        }, db, "rows/s is the combined rate");
        for (var i = 1; i <= 4; i++) await DropOutput($"SalesPart{i}");
    }
}

// ---- 8. Failure recovery: cancel a large load half-way, check the target is untouched, run again
if (Want("recovery") && Room("recovery", "Cancel and recover", 1.3))
{
    if (sqlConn is null) NotRun("recovery", "Cancel and recover", "SQLSERVER_TEST_PASSWORD not set");
    else
    {
        var p = (await pipelines.SaveAsync(new PipelineDefinition { Name = "Bench recovery", Source = new() { ConnectionId = sqlConn.Id, ObjectPath = "dbo.Sales" }, Columns = await Cols(sqlConn.Id, "dbo.Sales"),
            Target = new() { ConnectionId = sqlConn.Id, Schema = "dbo", Table = "SalesRecovery", Reconcile = false } })).Pipeline;
        await Bench.Exec(SqlCs(db), "SELECT TOP (1) * INTO dbo.SalesRecovery FROM dbo.Sales ORDER BY Id DESC");   // one row that a committed load would replace
        var runSvc = services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>();
        var queued = (await runSvc.RunNowAsync(p.Id)).Run.Id;
        var exec = Task.Run(() => agent.DrainAsync(queued));
        while (true)
        {
            var cur = await services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>().GetAsync(queued);
            if (cur.Run.Status == RunStatus.Running || cur.Run.IsFinished) break;   // ask as soon as it starts; the agent sees the request at its next progress report (every 3 s)
            await Task.Delay(100);
        }
        accessor.UserId = admin.Id;
        try { await services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>().CancelAsync(queued); }
        catch (ValidationException) { /* the load finished before the cancel landed; reported below */ }
        var cancelled = await exec;
        var untouched = Convert.ToInt64(await Bench.Scalar(SqlCs(db), "SELECT COUNT(*) FROM dbo.SalesRecovery")) == 1;
        Console.WriteLine($"  recovery: run {cancelled.Run.Status} after reading {cancelled.Run.RowsRead:N0} rows; target unchanged: {untouched}");
        var r = await Measure("recovery-rerun", "Load cancelled mid-way, target checked unchanged, then re-run", () => agent.RunAsync(p.Id), db,
            $"cancelled run: {cancelled.Run.Status}, {cancelled.Run.RowsRead:N0} rows read, {(cancelled.Run.Status == RunStatus.Succeeded ? "the load finished before the cancel landed, so this did not test recovery" : $"target unchanged after cancel: {(untouched ? "yes" : "NO")}")}");
        var after = Convert.ToInt64(await Bench.Scalar(SqlCs(db), "SELECT COUNT(*) FROM dbo.SalesRecovery"));
        var source = Convert.ToInt64(await Bench.Scalar(SqlCs(db), "SELECT COUNT(*) FROM dbo.Sales"));
        Console.WriteLine(after == source ? $"  recovery re-run: target has exactly the {source:N0} source rows" : $"  !! recovery re-run wrote {after:N0} rows, source has {source:N0}");
        await DropOutput("SalesRecovery");
    }
}

// ---- report
var md = new StringBuilder();
md.AppendLine($"## {label} rows · {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
md.AppendLine();
md.AppendLine($"Machine: {Environment.ProcessorCount} CPU, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1 << 30)} GB RAM, {RuntimeInfo()}. Agent engine in-process (Release build); databases in local containers.");
md.AppendLine();
md.AppendLine("| Scenario | Status | Time (s) | Rows read | Rows written | Rows/s | Peak memory (MB) | Memory growth (MB) | CPU % (all cores) | Target DB wrote (MB) | Note |");
md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");
foreach (var r in results)
    md.AppendLine($"| {r.Description} | {r.Status} | {r.Seconds:N1} | {r.RowsRead:N0} | {r.RowsWritten:N0} | {r.RowsPerSecond:N0} | {r.PeakMemoryMb:N0} | {r.MemoryGrowthMb:N0} | {r.CpuPercent:N1} | {r.TargetWrittenMb:N1} | {(r.Error ?? r.Note ?? "").Replace("|", "/")} |");
await File.WriteAllTextAsync(Path.Combine(outDir, $"results-{label}.md"), md.ToString());
Console.WriteLine(md.ToString());

if (sqlPw is { Length: > 0 } && !keep)
{
    SqlConnection.ClearAllPools();
    await Bench.Exec(SqlCs("master"), $"ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}];");
}
try { Directory.Delete(dataRoot, true); } catch (IOException) { }
return results.Any(r => r.Status is not ("Succeeded" or "Not run")) ? 1 : 0;

static string RuntimeInfo() => $".NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";

public sealed record BenchResult(string Scenario, string Description, long Rows, string Status, string? Error, double Seconds, long RowsRead, long RowsWritten, long RowsRejected,
    double RowsPerSecond, double PeakMemoryMb, double MemoryGrowthMb, double CpuPercent, double TargetWrittenMb, string? Note, List<string> Steps, List<StageMetric>? Stages = null);

sealed class BenchUser : ICurrentUserAccessor
{
    public Guid? UserId { get; set; }
    public Task<Guid?> GetUserIdAsync() => Task.FromResult(UserId);
    public string CorrelationId => "bench";
}

static class Bench
{
    public static ServiceProvider Services(string dataRoot, out BenchUser accessor)
    {
        // The upload limit is an install setting (MaxUploadMb); the benchmark raises it so the 10M+ CSV files can be loaded.
        var options = new MetadataOptions { DataPath = dataRoot, MaxUploadBytes = 8L * 1024 * 1024 * 1024 };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataEngineeringInfrastructure(options);
        services.AddDataEngineeringApplication();
        accessor = new BenchUser();
        services.AddSingleton<ICurrentUserAccessor>(accessor);
        services.AddSingleton<IEmailSender, DataEngineering.Notifications.SmtpEmailSender>();
        services.AddSingleton<ILlmHealthCheck, DataEngineering.AI.OpenAiCompatibleHealthCheck>();
        services.AddScoped<ILlmAnalyzer, DataEngineering.AI.OpenAiCompatibleAnalyzer>();
        services.AddSingleton<ILlmClient, DataEngineering.AI.ProviderLlmClient>();
        services.AddDataEngineeringIntelligence(dataRoot);
        return services.BuildServiceProvider();
    }

    /// <summary>Sales (Id, CustomerId, Region, Amount, OrderDate, Status, Modified) and Customers (100,000), generated in the server.</summary>
    public static string SeedSql(long rows) => $"""
        CREATE TABLE dbo.Customers (CustomerId int NOT NULL PRIMARY KEY, Name nvarchar(40) NOT NULL, Segment nvarchar(20) NOT NULL);
        WITH n AS (SELECT TOP (100000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
        INSERT INTO dbo.Customers SELECT i, CONCAT(N'Customer ', i), CASE i % 4 WHEN 0 THEN N'Retail' WHEN 1 THEN N'Corporate' WHEN 2 THEN N'Government' ELSE N'SME' END FROM n;
        CREATE TABLE dbo.Sales (Id int NOT NULL PRIMARY KEY, CustomerId int NOT NULL, Region nvarchar(20) NULL, Amount decimal(18,2) NOT NULL,
            OrderDate date NOT NULL, Status nvarchar(12) NOT NULL, Modified datetime2(3) NOT NULL);
        WITH d AS (SELECT n FROM (VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n)),
             n AS (SELECT TOP ({rows}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM d a, d b, d c, d e, d f, d g, d h, d k, d m)
        INSERT INTO dbo.Sales WITH (TABLOCK)
        SELECT i, 1 + i % 100000, CASE i % 5 WHEN 0 THEN N'Dubai' WHEN 1 THEN N'Abu Dhabi' WHEN 2 THEN N'Sharjah' WHEN 3 THEN N'Ajman' ELSE NULL END,
               CAST(i % 1000 AS decimal(18,2)) + 0.99, DATEADD(day, i % 730, '2024-01-01'), CASE WHEN i % 10 = 0 THEN N'Returned' ELSE N'Paid' END,
               DATEADD(second, i % 86400, '2025-01-01')
        FROM n;
        """;

    public static void WriteCsv(string path, long rows)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 20);
        w.WriteLine("Id,CustomerId,Region,Amount,OrderDate,Status");
        string[] regions = ["Dubai", "Abu Dhabi", "Sharjah", "Ajman", ""];
        var start = new DateTime(2024, 1, 1);
        for (long i = 1; i <= rows; i++)
        {
            w.Write(i); w.Write(','); w.Write(1 + i % 100000); w.Write(','); w.Write(regions[i % 5]); w.Write(',');
            w.Write((i % 1000).ToString(System.Globalization.CultureInfo.InvariantCulture)); w.Write(".99,");
            w.Write(start.AddDays(i % 730).ToString("yyyy-MM-dd")); w.Write(',');
            w.WriteLine(i % 10 == 0 ? "Returned" : "Paid");
        }
    }

    public static async Task SeedOracleAsync(string cs, long rows)
    {
        try { await OraExec(cs, "DROP TABLE BENCH_SALES PURGE"); } catch (Oracle.ManagedDataAccess.Client.OracleException) { }
        await OraExec(cs, "CREATE TABLE BENCH_SALES (ID NUMBER(12) NOT NULL, CUSTOMER_ID NUMBER(10) NOT NULL, REGION VARCHAR2(20), AMOUNT NUMBER(18,2) NOT NULL, ORDER_DATE DATE NOT NULL, STATUS VARCHAR2(12) NOT NULL) NOLOGGING");
        var side = (long)Math.Ceiling(Math.Sqrt(rows));
        await OraExec(cs, $"""
            INSERT /*+ APPEND */ INTO BENCH_SALES
            SELECT id, 1 + MOD(id, 100000), DECODE(MOD(id, 5), 0, 'Dubai', 1, 'Abu Dhabi', 2, 'Sharjah', 3, 'Ajman', NULL),
                   MOD(id, 1000) + 0.99, DATE '2024-01-01' + MOD(id, 730), CASE WHEN MOD(id, 10) = 0 THEN 'Returned' ELSE 'Paid' END
            FROM (SELECT (a.n - 1) * {side} + b.n AS id FROM (SELECT LEVEL n FROM dual CONNECT BY LEVEL <= {side}) a, (SELECT LEVEL n FROM dual CONNECT BY LEVEL <= {side}) b)
            WHERE id <= {rows}
            """, "COMMIT");
    }

    public static async Task OraExec(string cs, params string[] statements)
    {
        await using var c = new Oracle.ManagedDataAccess.Client.OracleConnection(cs);
        await c.OpenAsync();
        foreach (var s in statements)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = s; cmd.CommandTimeout = 3600;
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public static async Task Exec(string cs, string sql)
    {
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql; cmd.CommandTimeout = 3600;
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<object?> Scalar(string cs, string sql)
    {
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql; cmd.CommandTimeout = 600;
        return await cmd.ExecuteScalarAsync();
    }

    /// <summary>Bytes the database has written to its data and log files since it started (sys.dm_io_virtual_file_stats).</summary>
    public static async Task<long> BytesWrittenAsync(string cs) =>
        Convert.ToInt64(await Scalar(cs, "SELECT SUM(num_of_bytes_written) FROM sys.dm_io_virtual_file_stats(DB_ID(), NULL)"));
}
