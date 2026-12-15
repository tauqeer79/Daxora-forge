using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Npgsql;

internal static class WarehouseAcceptance
{
    public static async Task Publish(string domain, string fact, string[] dimensions, int? seed = null)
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
        var evidencePath = seed is null ? Environment.GetEnvironmentVariable("DAXORA_WAREHOUSE_EVIDENCE") : null;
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
            var currencies = domain=="treasury";
            var fkSql = string.Concat(references.Select(r => ", " + r)) + (currencies ? ", currency_code text" : "");
            var amounts = new decimal[] { 10.25m, 21.50m, 3.75m, -4.00m, 5.00m, 10.25m, 0.25m, 12.00m, 50m, 1m };
            if (seed is int value)
            {
                var random = new Random(value);
                amounts = Enumerable.Range(0,random.Next(12,100)).Select(_ => random.Next(-100000,100000)/100m).ToArray();
            }
            var initialTotal=amounts.Sum();
            var updatedTotal=initialTotal-amounts[0]+20.25m+7.50m;
            await RunSql($"CREATE TABLE {source}.{fact} (event_id int PRIMARY KEY, amount numeric(16,2), revision int, posted_on date{fkSql}); COMMENT ON COLUMN {source}.{fact}.amount IS 'Signed transaction amount'");
            for (int i=0; i<amounts.Length; i++)
            {
                var refs = string.Concat(codes.Select(b => ", " + (b + 1 + i%5))) + (currencies ? (i%2==0 ? ", 'EUR'" : ", 'USD'") : "");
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
            Assert.True(model.Entities.Where(e=>e.Id!=entity.Id).All(e=>e.Role==EntityRole.Dimension),
                "shared attribute labels must not turn dimensions into bridges");
            var declared = model.Relationships.Where(r => r.Evidence?.DeclaredConstraint is not null).ToList();
            Assert.Equal(dimensions.Length,declared.Count);
            var expectedEdges = dimensions.Select(name => (fact, name + "_ref", name, "id")).ToHashSet();
            var observedEdges = declared.Select(r => (
                model.Entities.Single(e => e.Id == r.FromEntityId).ObjectPath[(source.Length + 1)..],
                r.FromColumn,
                model.Entities.Single(e => e.Id == r.ToEntityId).ObjectPath[(source.Length + 1)..],
                r.ToColumn)).ToHashSet();
            var correct = expectedEdges.Intersect(observedEdges).Count();
            var incorrect = observedEdges.Except(expectedEdges).Count();
            var missing = expectedEdges.Except(observedEdges).Count();
            Assert.True(expectedEdges.SetEquals(observedEdges), $"Directed foreign-key endpoints differ: {incorrect} unexpected, {missing} missing.");
            foreach (var edge in declared)
                Assert.True((await models.DecideAsync(model.Id,edge.Id,true,null)).Accepted,"declared relationship approved");
            var made = await models.GeneratePipelinesAsync(model.Id,connection.Id,destination,true);
            using var agent = await InProcessAgents.CreateAsync(h);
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
            await Verify(amounts.Length,initialTotal);
            var aggregate = made.Select(x=>x.Pipeline).SingleOrDefault(p=>p.WarehouseSemantics!.Role=="Aggregate");
            async Task CheckAggregate(decimal expected, long events)
            {
                if(aggregate is null) return;
                var spec=aggregate.Steps.Single(step=>step.Kind==StepKind.Aggregate).Aggregates.Single(a=>a.Function==AggregateFunction.Sum && a.Column==Column("amount").Trim('"'));
                var aggregateTable=destination+".\"" + aggregate.Target.Table + "\"";
                Assert.Equal(expected,await Read<decimal>($"SELECT sum(\"{spec.Output}\") FROM {aggregateTable}"));
                Assert.Equal(events,Convert.ToInt64(await Read<object>($"SELECT sum(\"Row_Count\") FROM {aggregateTable}")));
            }
            await CheckAggregate(initialTotal,amounts.Length);
            if(currencies)
            {
                Assert.True(aggregate is not null,"monetary aggregate generated");
                var step=aggregate!.Steps.Single(s=>s.Kind==StepKind.Aggregate);
                var currency=Column("currency_code");
                Assert.True(step.Columns.Contains(currency.Trim('"')),"keep currencies separate");
                var sum=step.Aggregates.Single(a=>a.Function==AggregateFunction.Sum && a.Column==Column("amount").Trim('"')).Output;
                for(int i=0;i<2;i++)
                {
                    var code=i==0 ? "EUR" : "USD";
                    var actual=await Read<decimal>($"SELECT sum(\"{sum}\") FROM {destination}.\"{aggregate.Target.Table}\" WHERE {currency}='{code}'");
                    Assert.Equal(amounts.Where((_,n)=>n%2==i).Sum(),actual);
                }
            }
            foreach (var column in manifests.First(m=>m.PipelineId==basePipeline.Id).OutputColumns)
                Assert.True(manifests.First(m=>m.PipelineId==basePipeline.Id).DestinationCatalog!.Columns.Any(c=>c.Name==column.Name), "observed physical destination column");

            model=await models.GetAsync(model.Id);
            var refreshEntity=model.Entities.Single(e=>e.Id==entity.Id);
            Assert.Equal("revision",refreshEntity.WatermarkSource);
            refreshEntity.Refresh=WarehouseRefresh.IncrementalUpsert;
            await models.SaveDesignAsync(model);
            basePipeline=(await models.GeneratePipelinesAsync(model.Id,connection.Id,destination,false))
                .Select(x=>x.Pipeline).Single(p=>p.Source.ObjectPath==entity.ObjectPath);
            Assert.Equal(LoadMode.Incremental,basePipeline.LoadMode);
            Assert.Equal(WriteMode.Upsert,basePipeline.Target.WriteMode);
            async Task Refresh()
            {
                var run=await agent.RunAsync(basePipeline.Id);
                Assert.True(run.Run.Status==RunStatus.Succeeded,run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            await Refresh();
            await RunSql($"UPDATE {source}.{fact} SET amount=20.25,revision={amounts.Length+1} WHERE event_id=1; INSERT INTO {source}.{fact} (event_id,amount,revision,posted_on) VALUES ({amounts.Length+1},7.50,{amounts.Length+2},DATE '2024-12-01')");
            await Refresh();
            await Verify(amounts.Length+1,updatedTotal);
            await Refresh();
            await Verify(amounts.Length+1,updatedTotal);
            Assert.Equal(0L,manifests[^1].RowsRead);
            if(aggregate is not null)
            {
                var rebuilt=await agent.RunAsync(aggregate.Id);
                Assert.True(rebuilt.Run.Status==RunStatus.Succeeded,rebuilt.Run.Error);
                await CheckAggregate(updatedTotal,amounts.Length+1);
            }
            var policyChecks = new List<object>();
            if(seed is null && dimensions.Length==1)
            {
                var key=declared.Single().Evidence!.DeclaredConstraint!;
                await RunSql($"ALTER TABLE {source}.{fact} DROP CONSTRAINT \"{key}\"; INSERT INTO {source}.{fact} VALUES (99,8.00,100,DATE '2025-01-01',9999)");
                foreach (var policy in new[] { WarehouseOrphanPolicy.Defer, WarehouseOrphanPolicy.Quarantine, WarehouseOrphanPolicy.Strict })
                {
                    model=await models.GetAsync(model.Id);
                    model.OrphanPolicy=policy;
                    model.Entities.Single(e=>e.Id==entity.Id).Refresh=WarehouseRefresh.Replace;
                    await models.SaveDesignAsync(model);
                    var generated=await models.GeneratePipelinesAsync(model.Id,connection.Id,destination,true);
                    var policyFact=generated.Select(x=>x.Pipeline).Single(p=>p.Source.ObjectPath==entity.ObjectPath && p.WarehouseSemantics!.Role!="Aggregate");
                    var outcome=await agent.RunAsync(policyFact.Id);
                    Assert.Equal(policy==WarehouseOrphanPolicy.Strict ? RunStatus.Failed : RunStatus.Succeeded,outcome.Run.Status);
                    Assert.Equal(1L,outcome.Run.Quality.Single(q=>q.Kind==QualityRuleKind.ReferenceExists).Failed);
                    await Verify(policy==WarehouseOrphanPolicy.Defer ? 12 : 11,policy==WarehouseOrphanPolicy.Defer ? 135.50m : 127.50m);
                    if(policy==WarehouseOrphanPolicy.Quarantine) Assert.Equal(1L,outcome.Run.RowsRejected);
                    policyChecks.Add(new { Policy=policy.ToString(), Status=outcome.Run.Status.ToString(),outcome.Run.RowsWritten,outcome.Run.RowsRejected,
                        Violations=outcome.Run.Quality.Single(q=>q.Kind==QualityRuleKind.ReferenceExists).Failed, ActualTotal=await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}") });
                }
                model.OrphanPolicy=WarehouseOrphanPolicy.UnknownMember;
                await models.SaveDesignAsync(model);
                var unknownSchema=destination+"_members";
                await RunSql($"CREATE SCHEMA {unknownSchema}");
                try
                {
                    var resolvedPlans=await models.GeneratePipelinesAsync(model.Id,connection.Id,unknownSchema,true);
                    var factPlan=resolvedPlans.Select(x=>x.Pipeline).Single(p=>p.Source.ObjectPath==entity.ObjectPath && p.WarehouseSemantics!.Role!="Aggregate");
                    var published=factPlan.WarehouseSemantics!.Relationships.Single();
                    var parentTable=resolvedPlans.Select(x=>x.Pipeline).Single(p=>p.Source.ObjectPath==source+"."+dimensions[0]).Target.Table;
                    var joined=$"FROM {unknownSchema}.\"{factPlan.Target.Table}\" f LEFT JOIN {unknownSchema}.\"{parentTable}\" d ON f.\"{published.PublishedForeignKey}\"=d.\"{published.PublishedTargetKey}\"";
                    for(int round=0;round<2;round++)
                    {
                        if(round==1) await RunSql($"INSERT INTO {source}.{dimensions[0]} VALUES (9999,'Late member')");
                        foreach(var plan in resolvedPlans)
                        {
                            var completed=await agent.RunAsync(plan.Pipeline.Id);
                            Assert.True(completed.Run.Status==RunStatus.Succeeded,completed.Run.Error);
                        }
                        Assert.Equal(12L,await Read<long>($"SELECT count(*) {joined}"));
                        Assert.Equal(0L,await Read<long>($"SELECT count(*) {joined} WHERE d.\"{published.PublishedTargetKey}\" IS NULL"));
                        Assert.Equal(135.50m,await Read<decimal>($"SELECT sum(f.{Column("amount")}) {joined}"));
                        Assert.Equal(round==0 ? 2L : 1L,await Read<long>($"SELECT count(*) {joined} WHERE f.\"{published.PublishedForeignKey}\"='UNKNOWN'"));
                    }
                    policyChecks.Add(new { Policy="UnknownMember",Rows=12,FinancialTotal=135.50m,UnmatchedAfterJoin=0,
                        UnknownBefore=2,UnknownAfterLateDimension=1,Destination=unknownSchema, Manifest=await h.Get<RunAppService>().WarehouseManifestAsync((await agent.RunAsync(factPlan.Id)).Run.Id) });
                }
                finally { if(evidencePath is null) await RunSql($"DROP SCHEMA {unknownSchema} CASCADE"); }
            }
            if (evidencePath is not null)
            {
                var dir=Directory.CreateDirectory(Path.Combine(evidencePath,domain)).FullName;
                var options=new JsonSerializerOptions { WriteIndented=true };
                await File.WriteAllTextAsync(Path.Combine(dir,"publication.json"),JsonSerializer.Serialize(new { domain, source, destination,
                    SourceTables=dimensions.Length+1, SourceRows=amounts.Length+5*dimensions.Length, DeclaredRelationships=declared.Count,
                    RelationshipAccuracy=new { Correct=correct, Incorrect=incorrect, Missing=missing, Ambiguous=model.Relationships.Count(r => r.Evidence?.AmbiguousIdentity == true) }, Proposals=model.Relationships.Count, PolicyChecks=policyChecks, MeasuredRelationships=model.Relationships.Select(r=>new { Source=model.Entities.Single(e=>e.Id==r.FromEntityId).ObjectPath,r.FromColumn, Target=model.Entities.Single(e=>e.Id==r.ToEntityId).ObjectPath,r.ToColumn, r.Evidence, Status=r.Status.ToString() }), RecommendedStyle=model.Style.ToString(), ExpectedInitial=initialTotal, ExpectedFinal=updatedTotal, ActualFinal=await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}"),
                    DurationMs=timer.ElapsedMilliseconds, ProcessPeakBytes=Process.GetCurrentProcess().PeakWorkingSet64, Manifests=manifests },options));
                await File.WriteAllTextAsync(Path.Combine(dir,"pipelines.json"),JsonSerializer.Serialize(made.Select(x=>x.Pipeline),options));
                await File.WriteAllTextAsync(Path.Combine(dir,"warehouse-rows.json"),await Read<string>($"SELECT json_agg(t ORDER BY {Column("event_id")})::text FROM {table} t"));
            }
        }
        finally
        {
            if (evidencePath is null) await RunSql($"DROP SCHEMA {source} CASCADE; DROP SCHEMA {destination} CASCADE");
        }
    }
}
