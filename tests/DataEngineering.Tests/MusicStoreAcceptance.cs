using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Sql;
using Npgsql;

internal static class MusicStoreAcceptance
{
    public static async Task ConcurrentFirstWrites()
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL acceptance fixture unavailable");
            return;
        }
        var cs = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = int.Parse(port),
            Database = "postgres", Username = "daxora", Password = Environment.GetEnvironmentVariable("PGPASSWORD") }.ConnectionString;
        var schema = "first_publish_" + Guid.NewGuid().ToString("N")[..12];
        await using var db = new NpgsqlConnection(cs);
        await db.OpenAsync();
        async Task Write(string table, bool create)
        {
            var spec = new TargetTableSpec(schema, table, [new("id", new(CanonicalType.Int32), false)],
                WriteMode.Append, create, 32, 40);
            await using var writer = new AdoTableWriter(NpgsqlFactory.Instance, cs, new PostgresDialect(), spec);
            await writer.PrepareAsync(default);
            await writer.WriteBatchAsync([new object?[] { 1 }], default);
            await writer.CompleteAsync(default);
        }
        try
        {
            await Assert.Throws<InvalidOperationException>(() => Write("disabled", false));
            await Task.WhenAll(Enumerable.Range(1, 4).Select(i => Write("stream_" + i, true)));
            await using var count = new NpgsqlCommand("SELECT count(*) FROM pg_tables WHERE schemaname=@schema", db);
            count.Parameters.AddWithValue("schema", schema);
            Assert.Equal(4L, (long)(await count.ExecuteScalarAsync())!);
            for (var i = 1; i <= 4; i++)
            {
                await using var rows = new NpgsqlCommand($"SELECT count(*) FROM {schema}.stream_{i} WHERE id=1", db);
                Assert.Equal(1L, (long)(await rows.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE", db);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    public static async Task Publish()
    {
        var database = Environment.GetEnvironmentVariable("DAXORA_CHINOOK_DATABASE");
        if (database is null)
        {
            TestCoverage.Omit("Set DAXORA_CHINOOK_DATABASE to a disposable PostgreSQL copy of Chinook 1.4.5.");
            return;
        }
        var port = int.Parse(Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT")!);
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = port, Database = database, Username = "daxora", Password = password
        };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var clock = Stopwatch.StartNew();
        // The read-only source is the upstream digital music fixture. Each run owns a fresh destination.
        var destination = "music_dw_" + Guid.NewGuid().ToString("N")[..10];
        using var h = await Harness.CreateAsync();
        await h.As(AppRole.DataEngineer);
        var connection = await h.Connections.SaveAsync(new ConnectionInput
        {
            Name = "Digital music", Role = ConnectionRole.Both, ConnectorKey = "postgresql", NewSecret = password,
            Settings = new() { ["host"] = "127.0.0.1", ["port"] = port.ToString(), ["database"] = database,
                               ["username"] = "daxora", ["ssl"] = "Disable" }
        });
        var objects = new List<ObjectRef>();
        await using (var command = new NpgsqlCommand("select tablename from pg_tables where schemaname='public' order by tablename", db))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                objects.Add(new(connection.Id, connection.Name, "public." + reader.GetString(0)));
        Assert.Equal(11, objects.Count);
        var modeling = h.Get<ModelAppService>();
        var model = await modeling.CreateAsync("Music store", "", objects, null, true);
        var declared = model.Relationships.Where(r => r.Evidence?.DeclaredConstraint is not null).ToList();
        Assert.Equal(11, declared.Count);
        foreach (var relation in declared)
            Assert.True((await modeling.DecideAsync(model.Id, relation.Id, true, null)).Accepted, "Declared relationship");
        var plans = (await modeling.GeneratePipelinesAsync(model.Id, connection.Id, destination, true))
            .Select(p => p.Pipeline).ToList();
        using var agent = await InProcessAgents.CreateAsync(h);
        var manifests = new List<PublishedWarehouseManifest>();
        string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
        async Task<decimal> Scalar(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            return Convert.ToDecimal(await command.ExecuteScalarAsync());
        }
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var plan in plans)
            {
                var run = await agent.RunAsync(plan.Id);
                Assert.True(run.Run.Status == RunStatus.Succeeded, plan.Name + ": " + run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            var bases = plans.Where(p => p.WarehouseSemantics?.Role != "Aggregate").ToList();
            foreach (var obj in objects)
            {
                var columns = bases.Single(p => p.Source.ObjectPath == obj.Path);
                var source = "public." + Quote(obj.Path["public.".Length..]);
                var target = destination + "." + Quote(columns.Target.Table);
                Assert.Equal(await Scalar($"SELECT count(*) FROM {source}"), await Scalar($"SELECT count(*) FROM {target}"));
            }
            var invoice = bases.Single(p => p.Source.ObjectPath == "public.invoice");
            var line = bases.Single(p => p.Source.ObjectPath == "public.invoice_line");
            string Column(PipelineDefinition p, string name) => Quote(p.Columns.Single(c => c.SourceName == name).TargetName);
            var headers = destination + "." + Quote(invoice.Target.Table);
            var lines = destination + "." + Quote(line.Target.Table);
            Assert.Equal(412m, await Scalar($"SELECT count(DISTINCT {Column(invoice,"invoice_id")}) FROM {headers}"));
            Assert.Equal(2240m, await Scalar($"SELECT count(DISTINCT {Column(line,"invoice_line_id")}) FROM {lines}"));
            Assert.Equal(2328.60m, await Scalar($"SELECT sum({Column(invoice,"total")}) FROM {headers}"));
            Assert.Equal(2328.60m, await Scalar($"SELECT sum({Column(line,"unit_price")} * {Column(line,"quantity")}) FROM {lines}"));
            Assert.Equal(523.06m, await Scalar($"SELECT sum({Column(invoice,"total")}) FROM {headers} WHERE {Column(invoice,"billing_country")}='USA'"));
            Console.WriteLine($"        pass={pass + 1}, tables=11, headerRows=412, lineRows=2240, total=2328.60, USA=523.06");
        }
        var evidence = Environment.GetEnvironmentVariable("DAXORA_CHINOOK_EVIDENCE");
        if (evidence is not null)
        {
            Directory.CreateDirectory(evidence);
            var json = new JsonSerializerOptions(DataEngineering.Application.Operations.DesignJson.Options) { WriteIndented = true };
            File.WriteAllText(Path.Combine(evidence, "pipelines.json"), JsonSerializer.Serialize(plans, json));
            File.WriteAllText(Path.Combine(evidence, "publication.json"), JsonSerializer.Serialize(new
            {
                Destination = destination, Declared = declared.Count, Proposals = model.Relationships.Count,
                Design = model.Entities.Select(e => new { e.ObjectPath, e.Role }), Manifests = manifests,
                DurationMs = clock.ElapsedMilliseconds, ProcessPeakBytes = Process.GetCurrentProcess().PeakWorkingSet64
            }, json));
        }
        Console.WriteLine($"        generated={plans.Count} durationMs={clock.ElapsedMilliseconds}");
    }
}
