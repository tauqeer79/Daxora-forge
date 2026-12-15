using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Npgsql;

internal static class WarehouseAcceptance
{
    public static async Task Publish(string domain, string fact, string[] dimensions)
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL acceptance fixture unavailable");
            return;
        }
        var timer = Stopwatch.StartNew();
        var runKey = Guid.NewGuid().ToString("N")[..12];
        var source = "src_" + runKey;
        var destination = "dw_" + runKey;
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings = new NpgsqlConnectionStringBuilder { Host="127.0.0.1", Port=int.Parse(port), Database="postgres", Username="daxora", Password=password };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        async Task RunSql(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            await command.ExecuteNonQueryAsync();
        }
        async Task<T> Read<T>(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            return (T)(await command.ExecuteScalarAsync())!;
        }
        var evidencePath = Environment.GetEnvironmentVariable("DAXORA_WAREHOUSE_EVIDENCE");
        await RunSql($"CREATE SCHEMA {source}; CREATE SCHEMA {destination}");
        try
        {
            var references = new List<string>();
            var codes = new List<int>();
            for (int i=0; i<dimensions.Length; i++)
            {
                var dim = dimensions[i];
                var baseId = 100*(i+1);
                await RunSql($"CREATE TABLE {source}.{dim} (id int PRIMARY KEY, label text); INSERT INTO {source}.{dim} SELECT {baseId}+v,'Area '||v FROM generate_series(1,5) v");
                references.Add($"{dim}_ref int REFERENCES {source}.{dim}(id)");
                codes.Add(baseId);
            }
            var fkSql = string.Concat(references.Select(r => ", " + r));
            var amounts = new decimal[] { 10.25m, 21.50m, 3.75m, -4.00m, 5.00m, 10.25m, 0.25m, 12.00m, 50m, 1m };
            await RunSql($"CREATE TABLE {source}.{fact} (event_id int PRIMARY KEY, amount numeric(16,2), revision int, posted_on date{fkSql}); COMMENT ON COLUMN {source}.{fact}.amount IS 'Signed transaction amount'");
            for (int i=0; i<amounts.Length; i++)
            {
                var refs = string.Concat(codes.Select(b => ", " + (b + 1 + i%5)));
                await using var cmd = new NpgsqlCommand($"INSERT INTO {source}.{fact} VALUES (@id,@amount,@revision,DATE '2025-01-01'+@id{refs})",db);
                cmd.Parameters.AddWithValue("id",i+1);
                cmd.Parameters.AddWithValue("amount",amounts[i]);
                cmd.Parameters.AddWithValue("revision",i+1);
                await cmd.ExecuteNonQueryAsync();
            }
            using var h = await Harness.CreateAsync();
            await h.As(AppRole.Administrator);
            var connection = await h.Connections.SaveAsync(new ConnectionInput { Name = domain, ConnectorKey="postgresql", Role=ConnectionRole.Both,
                NewSecret=password, Settings=new() { ["host"]="127.0.0.1", ["port"]=port, ["database"]="postgres", ["username"]="daxora", ["ssl"]="Disable" } });
            var models = h.Get<ModelAppService>();
            var model = await models.CreateAsync(domain, "", dimensions.Append(fact).Select(n => new ObjectRef(connection.Id,domain,source+"."+n)).ToList(),null,true);
            var entity = model.Entities.Single(e => e.ObjectPath == source+"."+fact);
            Assert.Equal("Signed transaction amount",entity.Columns.Single(c => c.SourceName=="amount").Description);
            var declared = model.Relationships.Where(r => r.Evidence?.DeclaredConstraint is not null).ToList();
            Assert.Equal(dimensions.Length,declared.Count);
            foreach (var edge in declared)
                Assert.True((await models.DecideAsync(model.Id,edge.Id,true,null)).Accepted,"declared relationship approved");
            var made = await models.GeneratePipelinesAsync(model.Id,connection.Id,destination,true);
            var agent = await InProcessAgents.CreateAsync(h);
            var manifests = new List<PublishedWarehouseManifest>();
            foreach (var p in made.Select(x => x.Pipeline))
            {
                var run = await agent.RunAsync(p.Id);
                Assert.True(run.Run.Status == RunStatus.Succeeded,run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            var basePipeline = made.Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == entity.ObjectPath && p.WarehouseSemantics!.Role != "Aggregate");
            string Column(string name) => "\"" + basePipeline.Columns.Single(c => c.SourceName==name).TargetName + "\"";
            var table = destination+".\""+basePipeline.Target.Table+"\"";
            async Task Verify(long count,decimal total)
            {
                Assert.Equal(count,await Read<long>($"SELECT count(*) FROM {table}"));
                Assert.Equal(count,await Read<long>($"SELECT count(DISTINCT {Column("event_id")}) FROM {table}"));
                Assert.Equal(total,await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}"));
            }
            await Verify(10,110m);
            basePipeline.LoadMode=LoadMode.Incremental;
            basePipeline.Target.WriteMode=WriteMode.Upsert;
            foreach(var c in basePipeline.Columns) c.IsKey=c.SourceName=="event_id";
            basePipeline.WatermarkColumn=basePipeline.Columns.Single(c=>c.SourceName=="revision").TargetName;
            await h.Get<PipelineAppService>().SaveAsync(basePipeline);
            async Task Refresh()
            {
                var run=await agent.RunAsync(basePipeline.Id);
                Assert.True(run.Run.Status==RunStatus.Succeeded,run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            await Refresh();
            await RunSql($"UPDATE {source}.{fact} SET amount=20.25,revision=11 WHERE event_id=1; INSERT INTO {source}.{fact} (event_id,amount,revision,posted_on) VALUES (11,7.50,12,DATE '2024-12-01')");
            await Refresh();
            await Verify(11,127.50m);
            await Refresh();
            await Verify(11,127.50m);
            Assert.Equal(0L,manifests[^1].RowsRead);
            if (evidencePath is not null)
            {
                var dir=Directory.CreateDirectory(Path.Combine(evidencePath,domain)).FullName;
                var options=new JsonSerializerOptions { WriteIndented=true };
                await File.WriteAllTextAsync(Path.Combine(dir,"publication.json"),JsonSerializer.Serialize(new { domain, source, destination,
                    SourceTables=dimensions.Length+1, SourceRows=10+5*dimensions.Length, DeclaredRelationships=declared.Count,
                    Proposals=model.Relationships.Count, ExpectedInitial=110m, ExpectedFinal=127.50m, ActualFinal=await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}"),
                    DurationMs=timer.ElapsedMilliseconds, ProcessPeakBytes=Process.GetCurrentProcess().PeakWorkingSet64, Manifests=manifests },options));
                await File.WriteAllTextAsync(Path.Combine(dir,"warehouse-rows.json"),await Read<string>($"SELECT json_agg(t ORDER BY {Column("event_id")})::text FROM {table} t"));
            }
        }
        finally
        {
            if (evidencePath is null) await RunSql($"DROP SCHEMA {source} CASCADE; DROP SCHEMA {destination} CASCADE");
        }
    }
}
