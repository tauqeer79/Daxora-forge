using System.Diagnostics;
using System.Text.Json;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Npgsql;

internal static class WarehouseAcceptance
{
    public static async Task InventorySnapshots()
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        { TestCoverage.Omit("Private PostgreSQL acceptance fixture unavailable"); return; }
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings = new NpgsqlConnectionStringBuilder { Host="127.0.0.1", Port=int.Parse(port), Database="postgres", Username="daxora", Password=password };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var suffix=Guid.NewGuid().ToString("N")[..12];
        var source="inventory_"+suffix;
        var destination="dw_"+suffix;
        var evidence=Environment.GetEnvironmentVariable("DAXORA_WAREHOUSE_EVIDENCE");
        var duration=Stopwatch.StartNew();
        async Task Execute(string sql) { await using var cmd=new NpgsqlCommand(sql,db); await cmd.ExecuteNonQueryAsync(); }
        await Execute($"CREATE SCHEMA {source}; CREATE SCHEMA {destination};");
        try
        {
            await Execute($"""
                CREATE TABLE {source}.component(sku text PRIMARY KEY, description text);
                CREATE TABLE {source}.daily_position(sku text REFERENCES {source}.component, as_of date, quantity numeric(12,2), PRIMARY KEY(sku,as_of));
                CREATE TABLE {source}.inspection(sku text REFERENCES {source}.component, inspected_on date, PRIMARY KEY(sku,inspected_on));
                INSERT INTO {source}.component VALUES(' A','  Replacement plates for workshop  '),('A ','  Replacement pins for inspection  ');
                INSERT INTO {source}.daily_position VALUES(' A','2025-12-30',12.00),('A ','2025-12-30',4.00),(' A','2025-12-31',10.00),('A ','2025-12-31',7.00);
                INSERT INTO {source}.inspection VALUES(' A','2025-12-30'),(' A','2025-12-31'),('A ','2025-12-31');
                """);
            using var h=await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var conn=await h.Connections.SaveAsync(new ConnectionInput {Name="Stores",Role=ConnectionRole.Both,ConnectorKey="postgresql",NewSecret=password,
                Settings=new(){["host"]="127.0.0.1",["port"]=port,["database"]="postgres",["username"]="daxora",["ssl"]="Disable"}});
            var service=h.Get<ModelAppService>();
            var model=await service.CreateAsync("Stores","",new[]{"component","daily_position","inspection"}.Select(n=>new ObjectRef(conn.Id,conn.Name,source+"."+n)).ToList(),null,true);
            var stock=model.Entities.Single(e=>e.ObjectPath.EndsWith(".daily_position"));
            var visits=model.Entities.Single(e=>e.ObjectPath.EndsWith(".inspection"));
            Assert.Equal(ColumnSemantic.Date, stock.Columns.Single(c=>c.SourceName=="as_of").Semantic);
            Assert.Equal(ColumnSemantic.Date, visits.Columns.Single(c=>c.SourceName=="inspected_on").Semantic);
            Assert.Equal("Snapshot candidate",stock.FactPattern);
            Assert.Equal("Factless occurrence",visits.FactPattern);
            Assert.Equal(AggregationKind.None,stock.Columns.Single(c=>c.SourceName=="quantity").Aggregation);
            foreach(var r in model.Relationships.Where(r=>r.Evidence?.DeclaredConstraint is not null))
                Assert.True((await service.DecideAsync(model.Id,r.Id,true,null)).Accepted,"declared stock relationship");
            model=await service.GetAsync(model.Id);
            model.TextPolicy=WarehouseTextPolicy.TrimDescriptiveText;
            await service.SaveDesignAsync(model);
            var plans=(await service.GeneratePipelinesAsync(model.Id,conn.Id,destination,true)).Select(p=>p.Pipeline).ToList();
            using var agent=await InProcessAgents.CreateAsync(h);
            var manifests=new List<PublishedWarehouseManifest>();
            foreach(var plan in plans)
            {
                var completed=await agent.RunAsync(plan.Id);
                Assert.True(completed.Run.Status==RunStatus.Succeeded,completed.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(completed.Run.Id));
                Assert.True(!plan.Steps.SelectMany(s=>s.Aggregates).Any(a=>a.Function==AggregateFunction.Sum && string.Equals(a.Column,"Quantity",StringComparison.OrdinalIgnoreCase)),"snapshot stock must not sum across days");
            }
            var component=plans.Single(p=>p.Source.ObjectPath==source+".component");
            var key=component.Columns.Single(c=>c.SourceName=="sku");
            var description=component.Columns.Single(c=>c.SourceName=="description");
            Assert.True(!key.Trim && description.Trim,"trim descriptive padding while preserving literal natural keys");
            var evidenceColumn=component.WarehouseSemantics!.SourceColumns.Single(c=>c.SourceName=="description");
            Assert.Equal(2L,evidenceColumn.ObservedPaddedRows);
            Assert.Equal(2L,component.WarehouseSemantics.ProfileFindings.Single(f=>f.Kind=="Outer whitespace" && f.SourceColumns.Contains("description")).Count);
            await using(var labels=new NpgsqlCommand($"SELECT count(*) FROM {destination}.\"{component.Target.Table}\" WHERE \"{key.TargetName}\" IN (' A','A ') AND \"{description.TargetName}\"=btrim(\"{description.TargetName}\")",db))
                Assert.Equal(2L,(long)(await labels.ExecuteScalarAsync())!);
            var position=plans.Single(p=>p.WarehouseSemantics?.FactPattern=="Snapshot candidate" && p.WarehouseSemantics.Role=="Fact");
            Assert.Equal("SnapshotDate", position.WarehouseSemantics!.SourceColumns.Single(c => c.SourceName == "as_of").DateRole);
            Assert.True(position.WarehouseSemantics.SourceColumns.Single(c => c.SourceName == "quantity").AggregationContextSources.Contains("as_of"),
                "published balances require their as-of date");
            string Column(PipelineDefinition p,string sourceName) => "\"" + p.Columns.Single(c=>c.SourceName==sourceName).TargetName+"\"";
            await using var q=new NpgsqlCommand($"""
                SELECT {Column(position,"as_of")}::date,sum({Column(position,"quantity")}),count(*) FROM {destination}."{position.Target.Table}" GROUP BY 1 ORDER BY 1
                """,db);
            await using(var r=await q.ExecuteReaderAsync())
            {
                foreach(var expected in new[]{16m,17m}) { Assert.True(await r.ReadAsync(),"dated position"); Assert.Equal(expected,r.GetDecimal(1)); Assert.Equal(2L,r.GetInt64(2)); }
                Assert.True(!await r.ReadAsync(),"exact dates");
            }
            var inspection=plans.Single(p=>p.WarehouseSemantics?.FactPattern=="Factless occurrence" && p.WarehouseSemantics.Role=="Fact");
            await using var occurrences=new NpgsqlCommand($"SELECT count(*) FROM {destination}.\"{inspection.Target.Table}\"",db);
            Assert.Equal(3L,(long)(await occurrences.ExecuteScalarAsync())!);
            var stockAggregate=plans.Single(p=>p.Source.ObjectPath==source+".daily_position" && p.WarehouseSemantics?.Role=="Aggregate");
            await using(var groups=new NpgsqlCommand($"SELECT count(*) FROM {destination}.\"{stockAggregate.Target.Table}\"",db))
                Assert.Equal(2L,(long)(await groups.ExecuteScalarAsync())!);
            // Verify each literal SKU produces its own surrogate, and resolves independently.
            model=await service.GetAsync(model.Id);
            model.OrphanPolicy=WarehouseOrphanPolicy.UnknownMember;
            await service.SaveDesignAsync(model);
            var unknownSchema=destination+"_unknown";
            await Execute($"CREATE SCHEMA {unknownSchema}");
            try
            {
                var memberPlans=(await service.GeneratePipelinesAsync(model.Id,conn.Id,unknownSchema,false)).Select(p=>p.Pipeline).ToList();
                foreach(var plan in memberPlans)
                {
                    var run=await agent.RunAsync(plan.Id);
                    Assert.True(run.Run.Status==RunStatus.Succeeded,run.Run.Error);
                }
                var memberFact=memberPlans.Single(p=>p.Source.ObjectPath==source+".daily_position");
                var relation=memberFact.WarehouseSemantics!.Relationships.Single();
                var resolved=new NpgsqlCommandBuilder().QuoteIdentifier(relation.PublishedForeignKey!);
                var factTable=new NpgsqlCommandBuilder().QuoteIdentifier(memberFact.Target.Table);
                await using var qs=new NpgsqlCommand($"SELECT count(DISTINCT {resolved}),count(*) FILTER (WHERE {resolved}='UNKNOWN'),count(*) FROM {unknownSchema}.{factTable}",db);
                await using var values=await qs.ExecuteReaderAsync();
                Assert.True(await values.ReadAsync(),"snapshot surrogate rows");
                Assert.Equal(2L,values.GetInt64(0));
                Assert.Equal(0L,values.GetInt64(1));
                Assert.Equal(4L,values.GetInt64(2));
            }
            finally { await Execute($"DROP SCHEMA {unknownSchema} CASCADE"); }
            if(evidence!=null)
            {
                var dir=Directory.CreateDirectory(Path.Combine(evidence,"inventory")).FullName;
                var options=new JsonSerializerOptions{WriteIndented=true};
                await File.WriteAllTextAsync(Path.Combine(dir,"snapshots.json"), JsonSerializer.Serialize(new {source,destination,SourceTables=3,SourceRows=9,
                    ExpectedDailyTotals=new[]{16m,17m},VerifiedDailyTotals=new[]{16m,17m},ExpectedInspections=3,VerifiedInspections=3,
                    DurationMs=duration.ElapsedMilliseconds,ProcessPeakBytes=Process.GetCurrentProcess().PeakWorkingSet64,Manifests=manifests},options));
                await File.WriteAllTextAsync(Path.Combine(dir,"pipelines.json"),JsonSerializer.Serialize(plans,options));
            }
        }
        finally {if(evidence==null) await Execute($"DROP SCHEMA {source} CASCADE; DROP SCHEMA {destination} CASCADE"); }
    }

    public static async Task ProgressiveModel()
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL acceptance fixture unavailable");
            return;
        }
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings = new NpgsqlConnectionStringBuilder { Host="127.0.0.1", Port=int.Parse(port), Database="postgres", Username="daxora", Password=password };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var schema = "wide_" + Guid.NewGuid().ToString("N")[..12];
        async Task Sql(string text)
        {
            await using var command = new NpgsqlCommand(text, db);
            await command.ExecuteNonQueryAsync();
        }
        await Sql($"CREATE SCHEMA {schema}");
        try
        {
            var objects = new List<string> { "coordinate" };
            await Sql($"CREATE TABLE {schema}.coordinate (axis_a int,axis_b int,axis_c int,PRIMARY KEY(axis_c,axis_a,axis_b)); INSERT INTO {schema}.coordinate SELECT 100+x,200+y,300+z FROM generate_series(1,3) x,generate_series(1,3) y,generate_series(1,3) z");
            for (int i=0;i<54;i++)
            {
                var name = $"observation_{i:D2}";
                objects.Add(name);
                await Sql($"CREATE TABLE {schema}.{name} AS SELECT axis_b AS sample_b,axis_c AS sample_c,axis_a AS sample_a FROM {schema}.coordinate CROSS JOIN generate_series(1,2)");
            }
            using var h = await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var connection = await h.Connections.SaveAsync(new ConnectionInput { Name="Coordinates", ConnectorKey="postgresql", Role=ConnectionRole.Source,
                NewSecret=password, Settings=new() { ["host"]="127.0.0.1", ["port"]=port, ["database"]="postgres", ["username"]="daxora", ["ssl"]="Disable" } });
            var job = await h.Get<ProfileJobs>().SubmitModelAsync("Progressive coordinates","",
                objects.Select(o=>new ObjectRef(connection.Id,connection.Name,schema+"."+o)).ToList(),500,true);
            var worker = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetServices<Microsoft.Extensions.Hosting.IHostedService>(h.Services).OfType<ProfileJobWorker>().Single();
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await worker.StartAsync(limit.Token);
            try
            {
                ProfileJob? result;
                do {
                    await Task.Delay(100,limit.Token);
                    result = await h.Get<IProfileJobStore>().GetAsync(job.Id,limit.Token);
                } while (result?.Status is RunStatus.Queued or RunStatus.Running);
                Assert.True(result?.Status == RunStatus.Succeeded,result?.Error);
                var model = await h.Get<ModelAppService>().GetAsync(job.Id);
                var findings=model.CompositeCandidates.Where(r=>r.Columns.Count==3).ToList();
                Assert.Equal(55,result!.ProfileIds.Count);
                Assert.Equal(54,result.CandidateChecks[connection.Id].Checked);
                Assert.Equal(54,findings.Count);
                Assert.True(findings.Select(f=>f.Source).ToHashSet().SetEquals(objects.Skip(1).Select(o=>schema+"."+o)),"all expected source endpoints");
                Assert.True(findings.All(f=>f.Target==schema+".coordinate" && f.Columns.SequenceEqual([
                    new("sample_c","axis_c"),new("sample_a","axis_a"),new("sample_b","axis_b")]) && f.MatchedTuples==27 && !f.SourceUnique),"ordered maps, direction and complete overlap");
                Console.WriteLine("        55 profiled objects; 54 undocumented three-column relationships expected and found; 0 missing and 0 incorrect endpoints.");
            }
            finally { await worker.StopAsync(default); }
        }
        finally { await Sql($"DROP SCHEMA {schema} CASCADE"); }
    }

    public static async Task ConformedDimension()
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL acceptance fixture unavailable");
            return;
        }
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = int.Parse(port), Database = "postgres", Username = "daxora", Password = password };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var source = "hr_" + suffix;
        var warehouse = "dw_" + suffix;
        var path = Environment.GetEnvironmentVariable("DAXORA_WAREHOUSE_EVIDENCE");
        var timer = Stopwatch.StartNew();
        async Task Query(string command)
        {
            await using var cmd = new NpgsqlCommand(command, db);
            await cmd.ExecuteNonQueryAsync();
        }
        await Query($"CREATE SCHEMA {source}; CREATE SCHEMA {warehouse}");
        try
        {
            await Query($"""
                CREATE TABLE {source}.department(unit_code text PRIMARY KEY, title text);
                CREATE TABLE {source}.benefit_payment(voucher int PRIMARY KEY, unit text REFERENCES {source}.department, amount numeric(18,2), paid_on date);
                CREATE TABLE {source}.payroll_line(slip int PRIMARY KEY, cost_centre text REFERENCES {source}.department, gross_amount numeric(18,2), payroll_date date);
                INSERT INTO {source}.department VALUES ('N','Nord'),('S','Sud');
                INSERT INTO {source}.benefit_payment VALUES (41,'N',12.25,'2026-01-01'),(42,'N',-2.25,'2026-01-01'),(43,'S',7.00,'2026-01-02');
                INSERT INTO {source}.payroll_line VALUES (81,'N',1200,'2025-12-29'),(82,'N',700,'2026-01-01'),(83,'S',300,'2026-01-01'),(84,'S',300,'2026-01-01');
                """);
            using var h = await Harness.CreateAsync();
            await h.As(AppRole.Administrator);
            var connection = await h.Connections.SaveAsync(new ConnectionInput
            {
                Name = "Compensation",
                ConnectorKey = "postgresql",
                Role = ConnectionRole.Both,
                NewSecret = password,
                Settings = new() { ["host"] = "127.0.0.1", ["port"] = port, ["database"] = "postgres", ["username"] = "daxora", ["ssl"] = "Disable" }
            });
            var service = h.Get<ModelAppService>();
            var objects = new[] { "department", "benefit_payment", "payroll_line" };
            var model = await service.CreateAsync("Compensation", "", objects.Select(n => new ObjectRef(connection.Id, connection.Name, source + "." + n)).ToList(), null, true);
            Assert.True(model.Entities.Count(e => e.Role == EntityRole.Fact) == 2, "Two independently grained facts.");
            Assert.True(model.Entities.Single(e => e.ObjectPath.EndsWith(".department")).Role == EntityRole.Dimension, "Conformed department dimension.");
            Assert.True(model.Style == ModelStyle.Hybrid, "Shared dimension must preserve both fact grains.");
            var declared = model.Relationships.Where(r => r.Evidence?.DeclaredConstraint != null).ToList();
            Assert.Equal(2, declared.Count);
            foreach (var edge in declared) Assert.True((await service.DecideAsync(model.Id, edge.Id, true, null)).Accepted, "accept declared edge");
            model = await service.GetAsync(model.Id);
            model.IncludeCalendar = true;
            await service.SaveDesignAsync(model);
            var queue = h.Get<ProfileJobs>();
            var request = await queue.SubmitGenerationAsync(model.Id,connection.Id,warehouse,true);
            Assert.Equal(request.Id,(await queue.SubmitGenerationAsync(model.Id,connection.Id,warehouse,true)).Id);
            var worker = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetServices<Microsoft.Extensions.Hosting.IHostedService>(h.Services).OfType<ProfileJobWorker>().Single();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await worker.StartAsync(timeout.Token);
            var generated = new List<PipelineDefinition>();
            try
            {
                ProfileJob? state;
                do {
                    await Task.Delay(50,timeout.Token);
                    state = await h.Get<IProfileJobStore>().GetAsync(request.Id,timeout.Token);
                } while(state?.Status is RunStatus.Queued or RunStatus.Running);
                Assert.True(state?.Status==RunStatus.Succeeded,state?.Error);
                foreach(var id in state!.GeneratedPipelines)
                    generated.Add(await h.Get<PipelineAppService>().GetAsync(id));
            }
            finally { await worker.StopAsync(default); }
            using var agent = await InProcessAgents.CreateAsync(h);
            var manifests = new List<PublishedWarehouseManifest>();
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var pipeline in generated)
                {
                    var completed = await agent.RunAsync(pipeline.Id);
                    Assert.True(completed.Run.Status == RunStatus.Succeeded, completed.Run.Error);
                    if (pass == 1) manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(completed.Run.Id));
                }
                var calendars = generated.Where(p=>p.WarehouseSemantics?.Role=="DateDimension").ToList();
                Assert.Equal(2,calendars.Count);
                Assert.Equal(1,calendars.Select(p=>p.Target.Table).Distinct().Count());
                await using (var command = new NpgsqlCommand($"""
                    SELECT count(*),count(DISTINCT "Calendar_Date"),min("Iso_Week_Year"),min("Iso_Week"),min("Iso_Weekday"),max("Iso_Weekday")
                    FROM {warehouse}."{calendars[0].Target.Table}"
                    """,db))
                await using (var reader = await command.ExecuteReaderAsync())
                {
                    Assert.True(await reader.ReadAsync(),"calendar range");
                    Assert.Equal(5L,reader.GetInt64(0));
                    Assert.Equal(5L,reader.GetInt64(1));
                    Assert.Equal(2026,reader.GetInt32(2));
                    Assert.Equal(1,reader.GetInt32(3));
                    Assert.Equal(1,reader.GetInt32(4));
                    Assert.Equal(5,reader.GetInt32(5));
                }
                foreach (var (name, measure, foreign, key, expectedN, expectedS, count) in new[] {
                    ("payroll_line","gross_amount","cost_centre","slip",1900m,600m,4),
                    ("benefit_payment","amount","unit","voucher",10m,7m,3) })
                {
                    var plan = generated.Single(p => p.Source.ObjectPath == source + "." + name && p.WarehouseSemantics!.Role == "Fact");
                    var dim = generated.Single(p => p.WarehouseSemantics!.Role == "Dimension");
                    string Column(PipelineDefinition p, string original) => "\"" + p.Columns.Single(c => c.SourceName == original).TargetName + "\"";
                    await using var cmd = new NpgsqlCommand($"""
                        SELECT d.{Column(dim, "unit_code")},sum(f.{Column(plan, measure)}), count(*),count(DISTINCT f.{Column(plan, key)})
                        FROM {warehouse}."{plan.Target.Table}" f JOIN {warehouse}."{dim.Target.Table}" d
                        ON f.{Column(plan, foreign)}=d.{Column(dim, "unit_code")} GROUP BY 1 ORDER BY 1
                        """, db);
                    await using var reader = await cmd.ExecuteReaderAsync();
                    long rows = 0;
                    foreach (var (unit, total) in new[] { ("N", expectedN), ("S", expectedS) })
                    {
                        Assert.True(await reader.ReadAsync(), "Missing department");
                        Assert.Equal(unit, reader.GetString(0)); Assert.Equal(total, reader.GetDecimal(1));
                        Assert.Equal(reader.GetInt64(2), reader.GetInt64(3)); rows += reader.GetInt64(2);
                    }
                    Assert.True(!await reader.ReadAsync(), "Unexpected department");
                    Assert.Equal((long)count, rows);
                }
            }
            if (path != null)
            {
                var dir = Directory.CreateDirectory(Path.Combine(path, "compensation")).FullName;
                var options = new JsonSerializerOptions { WriteIndented = true };
                await File.WriteAllTextAsync(Path.Combine(dir, "constellation.json"), JsonSerializer.Serialize(new
                {
                    source,
                    destination = warehouse,
                    Design = model.Style.ToString(),
                    SourceRows = 9,
                    SourceTables = 3,
                    ExpectedPayroll = 2500m,
                    VerifiedPayroll = 2500m,
                    ExpectedBenefits = 17m,
                    VerifiedBenefits = 17m,
                    PayrollRows = 4,
                    BenefitRows = 3,
                    PublicationPasses = 2,
                    DurationMs = timer.ElapsedMilliseconds,
                    ProcessPeakBytes = Process.GetCurrentProcess().PeakWorkingSet64,
                    Manifests = manifests
                }, options));
                await File.WriteAllTextAsync(Path.Combine(dir, "pipelines.json"), JsonSerializer.Serialize(generated, options));
            }
        }
        finally { if (path == null) await Query($"DROP SCHEMA {source} CASCADE; DROP SCHEMA {warehouse} CASCADE"); }
    }

    public static async Task Publish(string domain, string fact, string[] dimensions, int? seed = null, int? volume = null)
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
        var settings = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = int.Parse(port), Database = "postgres", Username = "daxora", Password = password, CommandTimeout = volume.HasValue ? 300 : 30 };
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
            for (int i = 0; i < dimensions.Length; i++)
            {
                var dim = dimensions[i];
                var baseId = 100 * (i + 1);
                await RunSql($"CREATE TABLE {source}.{dim} (id int PRIMARY KEY, label text); INSERT INTO {source}.{dim} SELECT {baseId}+v,'Area '||v FROM generate_series(1,5) v");
                references.Add($"{dim}_ref int REFERENCES {source}.{dim}(id)");
                codes.Add(baseId);
            }
            var currencies = domain == "treasury";
            var fkSql = string.Concat(references.Select(r => ", " + r)) + (currencies ? ", currency_code text" : "");
            var amounts = new decimal[] { 10.25m, 21.50m, 3.75m, -4.00m, 5.00m, 10.25m, 0.25m, 12.00m, 50m, 1m };
            if (seed is int value)
            {
                var random = new Random(value);
                amounts = Enumerable.Range(0, random.Next(12, 100)).Select(_ => random.Next(-100000, 100000) / 100m).ToArray();
            }
            if (volume is int rows) amounts = Enumerable.Range(0, rows).Select(i => ((i % 2001) - 1000) / 100m).ToArray();
            var initialTotal = amounts.Sum();
            var updatedTotal = initialTotal - amounts[0] + 20.25m + 7.50m;
            await RunSql($"CREATE TABLE {source}.{fact} (event_id int PRIMARY KEY, amount numeric(16,2), revision int, posted_on date{fkSql}); COMMENT ON COLUMN {source}.{fact}.amount IS 'Signed transaction amount'");
            var members = string.Concat(codes.Select(b => $", {b}+1+((n-1)%5)"));
            var currencyExpression = currencies ? ", CASE WHEN n%2=1 THEN 'EUR' ELSE 'USD' END" : "";
            await using (var insert = new NpgsqlCommand($"""
                INSERT INTO {source}.{fact}
                SELECT n, amount, n, DATE '2025-01-01'+(n%365)::int{members}{currencyExpression}
                FROM unnest(@amounts::numeric[]) WITH ORDINALITY AS v(amount,n)
                """, db))
            {
                insert.Parameters.AddWithValue("amounts", amounts);
                await insert.ExecuteNonQueryAsync();
            }
            using var h = await Harness.CreateAsync();
            await h.As(AppRole.Administrator);
            var connection = await h.Connections.SaveAsync(new ConnectionInput
            {
                Name = domain,
                ConnectorKey = "postgresql",
                Role = ConnectionRole.Both,
                NewSecret = password,
                Settings = new() { ["host"] = "127.0.0.1", ["port"] = port, ["database"] = "postgres", ["username"] = "daxora", ["ssl"] = "Disable" }
            });
            var models = h.Get<ModelAppService>();
            var model = await models.CreateAsync(domain, "", dimensions.Append(fact).Select(n => new ObjectRef(connection.Id, domain, source + "." + n)).ToList(), null, true);
            var entity = model.Entities.Single(e => e.ObjectPath == source + "." + fact);
            Assert.Equal("Signed transaction amount", entity.Columns.Single(c => c.SourceName == "amount").Description);
            Assert.True(model.Entities.Where(e => e.Id != entity.Id).All(e => e.Role == EntityRole.Dimension),
                "shared attribute labels must not turn dimensions into bridges");
            var declared = model.Relationships.Where(r => r.Evidence?.DeclaredConstraint is not null).ToList();
            Assert.Equal(dimensions.Length, declared.Count);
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
                Assert.True((await models.DecideAsync(model.Id, edge.Id, true, null)).Accepted, "declared relationship approved");
            var made = await models.GeneratePipelinesAsync(model.Id, connection.Id, destination, true);
            using var agent = await InProcessAgents.CreateAsync(h);
            var manifests = new List<PublishedWarehouseManifest>();
            foreach (var p in made.Select(x => x.Pipeline))
            {
                var run = await agent.RunAsync(p.Id);
                Assert.True(run.Run.Status == RunStatus.Succeeded, run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            var basePipeline = made.Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == entity.ObjectPath && p.WarehouseSemantics!.Role != "Aggregate");
            string Column(string name) => "\"" + basePipeline.Columns.Single(c => c.SourceName == name).TargetName + "\"";
            var table = destination + ".\"" + basePipeline.Target.Table + "\"";
            async Task Verify(long count, decimal total)
            {
                Assert.Equal(count, await Read<long>($"SELECT count(*) FROM {table}"));
                Assert.Equal(count, await Read<long>($"SELECT count(DISTINCT {Column("event_id")}) FROM {table}"));
                Assert.Equal(total, await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}"));
            }
            await Verify(amounts.Length, initialTotal);
            var aggregate = made.Select(x => x.Pipeline).SingleOrDefault(p => p.WarehouseSemantics!.Role == "Aggregate");
            async Task CheckAggregate(decimal expected, long events)
            {
                if (aggregate is null) return;
                var spec = aggregate.Steps.Single(step => step.Kind == StepKind.Aggregate).Aggregates.Single(a => a.Function == AggregateFunction.Sum && a.Column == Column("amount").Trim('"'));
                var aggregateTable = destination + ".\"" + aggregate.Target.Table + "\"";
                Assert.Equal(expected, await Read<decimal>($"SELECT sum(\"{spec.Output}\") FROM {aggregateTable}"));
                Assert.Equal(events, Convert.ToInt64(await Read<object>($"SELECT sum(\"Row_Count\") FROM {aggregateTable}")));
            }
            await CheckAggregate(initialTotal, amounts.Length);
            if (currencies)
            {
                Assert.Equal(ColumnSemantic.Code, entity.Columns.Single(c => c.SourceName == "currency_code").Semantic);
                Assert.True(basePipeline.WarehouseSemantics!.SourceColumns.Single(c => c.SourceName == "amount").AggregationContextSources.Contains("currency_code"),
                    "published monetary measures retain their denomination source");
                Assert.True(aggregate is not null, "monetary aggregate generated");
                var step = aggregate!.Steps.Single(s => s.Kind == StepKind.Aggregate);
                var currency = Column("currency_code");
                Assert.True(step.Columns.Contains(currency.Trim('"')), "keep currencies separate");
                var sum = step.Aggregates.Single(a => a.Function == AggregateFunction.Sum && a.Column == Column("amount").Trim('"')).Output;
                for (int i = 0; i < 2; i++)
                {
                    var code = i == 0 ? "EUR" : "USD";
                    var actual = await Read<decimal>($"SELECT sum(\"{sum}\") FROM {destination}.\"{aggregate.Target.Table}\" WHERE {currency}='{code}'");
                    Assert.Equal(amounts.Where((_, n) => n % 2 == i).Sum(), actual);
                }
            }
            foreach (var column in manifests.First(m => m.PipelineId == basePipeline.Id).OutputColumns)
                Assert.True(manifests.First(m => m.PipelineId == basePipeline.Id).DestinationCatalog!.Columns.Any(c => c.Name == column.Name), "observed physical destination column");

            model = await models.GetAsync(model.Id);
            var refreshEntity = model.Entities.Single(e => e.Id == entity.Id);
            Assert.Equal("revision", refreshEntity.WatermarkSource);
            refreshEntity.Refresh = WarehouseRefresh.IncrementalUpsert;
            await models.SaveDesignAsync(model);
            basePipeline = (await models.GeneratePipelinesAsync(model.Id, connection.Id, destination, false))
                .Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == entity.ObjectPath);
            Assert.Equal(LoadMode.Incremental, basePipeline.LoadMode);
            Assert.Equal(WriteMode.Upsert, basePipeline.Target.WriteMode);
            async Task Refresh()
            {
                var run = await agent.RunAsync(basePipeline.Id);
                Assert.True(run.Run.Status == RunStatus.Succeeded, run.Run.Error);
                manifests.Add(await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id));
            }
            await Refresh();
            await RunSql($"UPDATE {source}.{fact} SET amount=20.25,revision={amounts.Length + 1} WHERE event_id=1; INSERT INTO {source}.{fact} (event_id,amount,revision,posted_on) VALUES ({amounts.Length + 1},7.50,{amounts.Length + 2},DATE '2024-12-01')");
            await Refresh();
            await Verify(amounts.Length + 1, updatedTotal);
            await Refresh();
            await Verify(amounts.Length + 1, updatedTotal);
            Assert.Equal(0L, manifests[^1].RowsRead);
            if (aggregate is not null)
            {
                var rebuilt = await agent.RunAsync(aggregate.Id);
                Assert.True(rebuilt.Run.Status == RunStatus.Succeeded, rebuilt.Run.Error);
                await CheckAggregate(updatedTotal, amounts.Length + 1);
            }
            var policyChecks = new List<object>();
            if (seed is null && dimensions.Length == 1)
            {
                var key = declared.Single().Evidence!.DeclaredConstraint!;
                await RunSql($"ALTER TABLE {source}.{fact} DROP CONSTRAINT \"{key}\"; INSERT INTO {source}.{fact} VALUES (99,8.00,100,DATE '2025-01-01',9999)");
                foreach (var policy in new[] { WarehouseOrphanPolicy.Defer, WarehouseOrphanPolicy.Quarantine, WarehouseOrphanPolicy.Strict })
                {
                    model = await models.GetAsync(model.Id);
                    model.OrphanPolicy = policy;
                    model.Entities.Single(e => e.Id == entity.Id).Refresh = WarehouseRefresh.Replace;
                    await models.SaveDesignAsync(model);
                    var generated = await models.GeneratePipelinesAsync(model.Id, connection.Id, destination, true);
                    var policyFact = generated.Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == entity.ObjectPath && p.WarehouseSemantics!.Role != "Aggregate");
                    var outcome = await agent.RunAsync(policyFact.Id);
                    Assert.Equal(policy == WarehouseOrphanPolicy.Strict ? RunStatus.Failed : RunStatus.Succeeded, outcome.Run.Status);
                    Assert.Equal(1L, outcome.Run.Quality.Single(q => q.Kind == QualityRuleKind.ReferenceExists).Failed);
                    await Verify(policy == WarehouseOrphanPolicy.Defer ? 12 : 11, policy == WarehouseOrphanPolicy.Defer ? 135.50m : 127.50m);
                    if (policy == WarehouseOrphanPolicy.Quarantine)
                    {
                        Assert.Equal(1L, outcome.Run.RowsRejected);
                        Assert.Equal(1L, outcome.Run.Metrics!.QuarantinedRows);
                        policyFact.QualityRules.Single(r => r.Kind == QualityRuleKind.ReferenceExists).Severity = QualitySeverity.Reject;
                        await h.Get<PipelineAppService>().SaveAsync(policyFact);
                        var unaccounted = await agent.RunAsync(policyFact.Id);
                        Assert.Equal(RunStatus.Failed, unaccounted.Run.Status);
                        await Verify(11, 127.50m);
                    }
                    policyChecks.Add(new
                    {
                        Policy = policy.ToString(),
                        Status = outcome.Run.Status.ToString(),
                        outcome.Run.RowsWritten,
                        outcome.Run.RowsRejected,
                        Violations = outcome.Run.Quality.Single(q => q.Kind == QualityRuleKind.ReferenceExists).Failed,
                        ActualTotal = await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}")
                    });
                }
                model.OrphanPolicy = WarehouseOrphanPolicy.UnknownMember;
                await models.SaveDesignAsync(model);
                var unknownSchema = destination + "_members";
                await RunSql($"CREATE SCHEMA {unknownSchema}");
                try
                {
                    var resolvedPlans = await models.GeneratePipelinesAsync(model.Id, connection.Id, unknownSchema, true);
                    var factPlan = resolvedPlans.Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == entity.ObjectPath && p.WarehouseSemantics!.Role != "Aggregate");
                    var published = factPlan.WarehouseSemantics!.Relationships.Single();
                    var parentTable = resolvedPlans.Select(x => x.Pipeline).Single(p => p.Source.ObjectPath == source + "." + dimensions[0]).Target.Table;
                    var joined = $"FROM {unknownSchema}.\"{factPlan.Target.Table}\" f LEFT JOIN {unknownSchema}.\"{parentTable}\" d ON f.\"{published.PublishedForeignKey}\"=d.\"{published.PublishedTargetKey}\"";
                    for (int round = 0; round < 2; round++)
                    {
                        if (round == 1) await RunSql($"INSERT INTO {source}.{dimensions[0]} VALUES (9999,'Late member')");
                        foreach (var plan in resolvedPlans)
                        {
                            var completed = await agent.RunAsync(plan.Pipeline.Id);
                            Assert.True(completed.Run.Status == RunStatus.Succeeded, completed.Run.Error);
                        }
                        Assert.Equal(12L, await Read<long>($"SELECT count(*) {joined}"));
                        Assert.Equal(0L, await Read<long>($"SELECT count(*) {joined} WHERE d.\"{published.PublishedTargetKey}\" IS NULL"));
                        Assert.Equal(135.50m, await Read<decimal>($"SELECT sum(f.{Column("amount")}) {joined}"));
                        Assert.Equal(round == 0 ? 2L : 1L, await Read<long>($"SELECT count(*) {joined} WHERE f.\"{published.PublishedForeignKey}\"='UNKNOWN'"));
                    }
                    policyChecks.Add(new
                    {
                        Policy = "UnknownMember",
                        Rows = 12,
                        FinancialTotal = 135.50m,
                        UnmatchedAfterJoin = 0,
                        UnknownBefore = 2,
                        UnknownAfterLateDimension = 1,
                        Destination = unknownSchema,
                        Manifest = await h.Get<RunAppService>().WarehouseManifestAsync((await agent.RunAsync(factPlan.Id)).Run.Id)
                    });
                }
                finally { if (evidencePath is null) await RunSql($"DROP SCHEMA {unknownSchema} CASCADE"); }
            }
            if (volume.HasValue) Console.WriteLine($"        volume={amounts.Length} rows; signed expected and observed {updatedTotal}; refresh rows={amounts.Length + 1}; quiet read={manifests[^1].RowsRead}; duration={timer.ElapsedMilliseconds} ms; process peak={Process.GetCurrentProcess().PeakWorkingSet64} bytes");
            if (evidencePath is not null)
            {
                var dir = Directory.CreateDirectory(Path.Combine(evidencePath, domain)).FullName;
                var options = new JsonSerializerOptions { WriteIndented = true };
                await File.WriteAllTextAsync(Path.Combine(dir, "publication.json"), JsonSerializer.Serialize(new
                {
                    domain,
                    source,
                    destination,
                    SourceTables = dimensions.Length + 1,
                    SourceRows = amounts.Length + 5 * dimensions.Length,
                    DeclaredRelationships = declared.Count,
                    RelationshipAccuracy = new { Correct = correct, Incorrect = incorrect, Missing = missing, Ambiguous = model.Relationships.Count(r => r.Evidence?.AmbiguousIdentity == true) },
                    Proposals = model.Relationships.Count,
                    PolicyChecks = policyChecks,
                    MeasuredRelationships = model.Relationships.Select(r => new { Source = model.Entities.Single(e => e.Id == r.FromEntityId).ObjectPath, r.FromColumn, Target = model.Entities.Single(e => e.Id == r.ToEntityId).ObjectPath, r.ToColumn, r.Evidence, Status = r.Status.ToString() }),
                    RecommendedStyle = model.Style.ToString(),
                    ExpectedInitial = initialTotal,
                    ExpectedFinal = updatedTotal,
                    ActualFinal = await Read<decimal>($"SELECT sum({Column("amount")}) FROM {table}"),
                    DurationMs = timer.ElapsedMilliseconds,
                    ProcessPeakBytes = Process.GetCurrentProcess().PeakWorkingSet64,
                    Manifests = manifests
                }, options));
                await File.WriteAllTextAsync(Path.Combine(dir, "pipelines.json"), JsonSerializer.Serialize(made.Select(x => x.Pipeline), options));
                await File.WriteAllTextAsync(Path.Combine(dir, "warehouse-rows.json"), await Read<string>($"SELECT json_agg(t ORDER BY {Column("event_id")})::text FROM {table} t"));
            }
        }
        finally
        {
            if (evidencePath is null) await RunSql($"DROP SCHEMA {source} CASCADE; DROP SCHEMA {destination} CASCADE");
        }
    }
}
