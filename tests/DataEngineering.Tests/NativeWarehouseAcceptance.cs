using System.Data.Common;
using System.Diagnostics;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

internal static class NativeWarehouseAcceptance
{
    private sealed record Invoice(long Id,long Region,decimal Amount);

    private static async Task<List<Invoice>> ReadInvoices(DbConnection db,string sql)
    {
        await using var query=db.CreateCommand();
        query.CommandText=sql;
        await using var reader=await query.ExecuteReaderAsync();
        var rows=new List<Invoice>();
        while(await reader.ReadAsync()) rows.Add(new(Convert.ToInt64(reader.GetValue(0)),Convert.ToInt64(reader.GetValue(1)),Convert.ToDecimal(reader.GetValue(2))));
        return rows;
    }

    private static async Task<bool> SaveEvidence(string provider,object report,object designs)
    {
        if(Environment.GetEnvironmentVariable("DAXORA_NATIVE_EVIDENCE") is not { Length:>0 } root) return false;
        var dir=Directory.CreateDirectory(Path.Combine(root,provider)).FullName;
        var json=new System.Text.Json.JsonSerializerOptions {WriteIndented=true};
        await File.WriteAllTextAsync(Path.Combine(dir,"native-publication.json"),System.Text.Json.JsonSerializer.Serialize(report,json));
        await File.WriteAllTextAsync(Path.Combine(dir,"pipelines.json"),System.Text.Json.JsonSerializer.Serialize(designs,json));
        return true;
    }
    public static async Task DremioPublication()
    {
        var url=Environment.GetEnvironmentVariable("DAXORA_DREMIO_FIXTURE_URL");
        var secret=Environment.GetEnvironmentVariable("DAXORA_DREMIO_FIXTURE");
        var port=Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT");
        if(url is null || secret is null || port is null)
        { TestCoverage.Omit("Private Dremio and PostgreSQL pair unavailable"); return; }
        var settings=new Dictionary<string,string>{["url"]=url,["username"]="daxora_qa",["schemaFilter"]="DaxoraQA"};
        var ctx=new DataEngineering.Connectors.Abstractions.ConnectorContext(settings,secret,TimeSpan.FromMinutes(2));
        var adapter=new DataEngineering.Connectors.Dremio.DremioConnector();
        var watch=Stopwatch.StartNew();
        var objects=await adapter.DiscoverAsync(ctx,default);
        var view=objects.Objects.Single(o=>o.Name=="receivables");
        var catalog=(await adapter.ReadDeclaredSchemaAsync(ctx,view.Path,default))!;
        Assert.Equal(3,catalog.Columns.Count);
        var amount=catalog.Columns.Single(c=>c.Name.Equals("amount",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(12,amount.Precision);
        Assert.Equal(2,amount.Scale);
        Assert.Equal(ConstraintCatalogCoverage.Unavailable,catalog.ConstraintCoverage);
        var password=Environment.GetEnvironmentVariable("PGPASSWORD");
        await using var db=new NpgsqlConnection(new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=int.Parse(port),Database="postgres",Username="daxora",Password=password}.ConnectionString);
        await db.OpenAsync();
        var schema="dremio_dw_"+Guid.NewGuid().ToString("N")[..10];
        async Task Execute(string sql){await using var command=new NpgsqlCommand(sql,db);await command.ExecuteNonQueryAsync();}
        var retained=false;
        await Execute($"CREATE SCHEMA {schema}");
        try
        {
            using var h=await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var src=await h.Connections.SaveAsync(new ConnectionInput{Name="Lake",ConnectorKey="dremio",Role=ConnectionRole.Source,Settings=settings,NewSecret=secret});
            var dst=await h.Connections.SaveAsync(new ConnectionInput{Name="Warehouse",ConnectorKey="postgresql",Role=ConnectionRole.Both,NewSecret=password,
                Settings=new(){["host"]="127.0.0.1",["port"]=port,["database"]="postgres",["username"]="daxora",["ssl"]="Disable"}});
            var modeling=h.Get<ModelAppService>();
            var model=await modeling.CreateAsync("Receivables","",[new ObjectRef(src.Id,src.Name,view.Path)],null,true);
            Assert.Equal(EntityRole.Fact,model.Entities.Single().Role);
            var plans=(await modeling.GeneratePipelinesAsync(model.Id,dst.Id,schema,false)).Select(p=>p.Pipeline).ToList();
            var design=plans.Single();
            using var agent=await InProcessAgents.CreateAsync(h);
            var manifests=new List<PublishedWarehouseManifest>();
            var loaded=new List<object>();
            for(var pass=0;pass<2;pass++)
            {
                var run=await agent.RunAsync(design.Id);
                Assert.True(run.Run.Status==RunStatus.Succeeded,run.Run.Error);
                var manifest=await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id);
                manifests.Add(manifest);
                Assert.Equal(3L,manifest.RowsRead);
                string Map(string name)=>new NpgsqlCommandBuilder().QuoteIdentifier(design.Columns.Single(c=>c.SourceName.Equals(name,StringComparison.OrdinalIgnoreCase)).TargetName);
                var table=new NpgsqlCommandBuilder().QuoteIdentifier(design.Target.Table);
                await using var q=new NpgsqlCommand($"SELECT count(*),count(distinct {Map("invoice_id")}),sum({Map("amount")}) FROM {schema}.{table}",db);
                await using var r=await q.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync(),"Dremio publication");
                Assert.Equal(3L,r.GetInt64(0)); Assert.Equal(3L,r.GetInt64(1)); Assert.Equal(14.25m,r.GetDecimal(2));
            }
            var quote=new NpgsqlCommandBuilder();
            string Column(string name)=>quote.QuoteIdentifier(design.Columns.Single(c=>c.SourceName.Equals(name,StringComparison.OrdinalIgnoreCase)).TargetName);
            await using(var detail=new NpgsqlCommand($"SELECT {Column("invoice_id")},{Column("amount")} FROM {schema}.{quote.QuoteIdentifier(design.Target.Table)} ORDER BY 1",db))
            await using(var values=await detail.ExecuteReaderAsync())
            {
                foreach(var (id,expected) in new[]{(11,12.50m),(12,-2m),(13,3.75m)})
                {
                    Assert.True(await values.ReadAsync(),"Dremio invoice");
                    Assert.Equal((long)id,Convert.ToInt64(values.GetValue(0)));
                    Assert.Equal(expected,values.GetDecimal(1));
                    loaded.Add(new {Id=values.GetValue(0),Amount=values.GetDecimal(1)});
                }
            }
            retained=await SaveEvidence("dremio",new {Destination=schema,Source=view.Path,SourceCatalog=catalog,Manifests=manifests,
                ActualRows=loaded,ExpectedCount=3,ExpectedSum=14.25m,DurationMs=watch.ElapsedMilliseconds,ProcessPeakBytes=Process.GetCurrentProcess().PeakWorkingSet64},plans);
            Console.WriteLine($"        Dremio view to PostgreSQL, 1 source and 1 destination, 3 IDs, signed 14.25, 2 publications, source DECIMAL(12,2), elapsedMs={watch.ElapsedMilliseconds} processPeak={Process.GetCurrentProcess().PeakWorkingSet64}");
        }
        finally {if(!retained) await Execute($"DROP SCHEMA {schema} CASCADE");}
    }
    // Both source services run in disposable private containers. The independent
    // destination check uses PostgreSQL directly after the runtime publishes.
    public static async Task Publish(string provider)
    {
        var oracle = provider == "oracle";
        var prefix = oracle ? "DAXORA_ORACLE" : "DAXORA_MYSQL";
        var host = Environment.GetEnvironmentVariable(prefix+"_ADDRESS");
        var secret = Environment.GetEnvironmentVariable(prefix+"_FIXTURE");
        var pgPort = Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT");
        if (host is null || secret is null || pgPort is null)
        {
            TestCoverage.Omit("Private source and destination pair unavailable");
            return;
        }
        var watch = Stopwatch.StartNew();
        var user = oracle ? "DAXORA_QA" : "daxora_qa";
        var owner = oracle ? "DAXORA_QA" : "daxora_catalog_fixture";
        var sourceDatabase = oracle ? "FREEPDB1" : owner;
        var sourcePort = oracle ? "1521" : "3306";
        var sourceSettings = new Dictionary<string,string> { ["host"]=host, ["port"]=sourcePort,
            ["database"]=sourceDatabase, ["username"]=user, ["ssl"]="Required", ["schemaFilter"]=owner };
        var suffix = Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();
        var lookup = "REGION_"+suffix;
        var ledger = "INVOICE_"+suffix;
        var wh = "native_dw_"+suffix.ToLowerInvariant();
        var sourceContext = new DataEngineering.Connectors.Abstractions.ConnectorContext(sourceSettings,secret,TimeSpan.FromSeconds(60));
        await using DbConnection input = oracle
            ? new OracleConnection(DataEngineering.Connectors.Oracle.OracleConnector.BuildConnectionString(sourceContext))
            : new MySqlConnector.MySqlConnection(new MySqlConnector.MySqlConnectionStringBuilder {
                Server=host, Database=owner, UserID=user, Password=secret, SslMode=MySqlConnector.MySqlSslMode.Required }.ConnectionString);
        await input.OpenAsync();
        var pgPassword=Environment.GetEnvironmentVariable("PGPASSWORD");
        await using var destination=new NpgsqlConnection(new NpgsqlConnectionStringBuilder {
            Host="127.0.0.1",Port=int.Parse(pgPort),Database="postgres",Username="daxora",Password=pgPassword }.ConnectionString);
        await destination.OpenAsync();
        async Task Execute(DbConnection db,string sql)
        {
            await using var cmd=db.CreateCommand();
            cmd.CommandText=sql;
            await cmd.ExecuteNonQueryAsync();
        }
        await Execute(destination,$"CREATE SCHEMA {wh}");
        var created=new List<string>();
        var retained=false;
        try
        {
            await Execute(input,$"CREATE TABLE {owner}.{lookup}(REGION_ID INTEGER PRIMARY KEY, DESCRIPTION VARCHAR(60))");
            created.Add(lookup);
            await Execute(input,$"CREATE TABLE {owner}.{ledger}(INVOICE_ID INTEGER PRIMARY KEY, REGION_REF INTEGER, AMOUNT DECIMAL(12,2), FOREIGN KEY(REGION_REF) REFERENCES {owner}.{lookup}(REGION_ID))");
            created.Add(ledger);
            foreach(var (id,label) in new[]{(1,"North"),(2,"South")})
                await Execute(input,$"INSERT INTO {owner}.{lookup} VALUES({id},'{label}')");
            foreach(var values in new[]{"(11,1,12.50)","(12,1,-2.00)","(13,2,3.75)"})
                await Execute(input,$"INSERT INTO {owner}.{ledger} VALUES{values}");
            await Execute(input,"COMMIT");
            using var h=await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var src=await h.Connections.SaveAsync(new ConnectionInput {Name="Operational",ConnectorKey=provider,Role=ConnectionRole.Source,NewSecret=secret,Settings=sourceSettings});
            var dst=await h.Connections.SaveAsync(new ConnectionInput {Name="Analytics",ConnectorKey="postgresql",Role=ConnectionRole.Both,NewSecret=pgPassword,
                Settings=new(){["host"]="127.0.0.1",["port"]=pgPort,["database"]="postgres",["username"]="daxora",["ssl"]="Disable"}});
            var modeling=h.Get<ModelAppService>();
            var model=await modeling.CreateAsync("Receivables","",new[]{lookup,ledger}.Select(t=>new ObjectRef(src.Id,src.Name,owner+"."+t)).ToList(),null,true);
            var relation=model.Relationships.Single(r=>r.Evidence?.DeclaredConstraint is not null);
            Assert.Equal(2L,relation.Evidence!.Matched);
            Assert.True((await modeling.DecideAsync(model.Id,relation.Id,true,null)).Accepted,"native relationship");
            var pipelines=(await modeling.GeneratePipelinesAsync(model.Id,dst.Id,wh,true)).Select(d=>d.Pipeline).ToList();
            var fact=pipelines.Single(p=>p.Source.ObjectPath==owner+"."+ledger && p.WarehouseSemantics?.Role=="Fact");
            string Output(string source)=>new NpgsqlCommandBuilder().QuoteIdentifier(fact.Columns.Single(c=>c.SourceName.Equals(source,StringComparison.OrdinalIgnoreCase)).TargetName);
            using var agent=await InProcessAgents.CreateAsync(h);
            var snapshots=new List<object>();
            var manifests=new List<PublishedWarehouseManifest>();
            foreach(var round in new[]{0,1,2})
            {
                if(round==1)
                {
                    await Execute(input,$"UPDATE {owner}.{ledger} SET AMOUNT=13.50 WHERE INVOICE_ID=11");
                    await Execute(input,$"INSERT INTO {owner}.{ledger} VALUES(14,2,4.25)");
                    await Execute(input,"COMMIT");
                }
                foreach(var plan in pipelines)
                {
                    var run=await agent.RunAsync(plan.Id);
                    Assert.True(run.Run.Status==RunStatus.Succeeded,run.Run.Error);
                    var manifest=await h.Get<RunAppService>().WarehouseManifestAsync(run.Run.Id);
                    manifests.Add(manifest);
                    if (plan.Id == fact.Id)
                    {
                        var physical = manifest.Semantics.Relationships.Single();
                        Assert.Equal("NoVisibleDeclaration",physical.DestinationConstraintState);
                        Assert.Equal(1,physical.DestinationMembers.Count);
                        Assert.Equal(fact.Columns.Single(c=>c.SourceName=="REGION_REF").TargetName,physical.DestinationMembers[0].Source);
                        Assert.True(physical.PublishedTarget?.StartsWith(wh+".",StringComparison.Ordinal)==true,"physical parent path");
                    }
                    Assert.True(manifest.DestinationCatalog is not null && manifest.OutputColumns.Count>0,"published manifest");
                }
                var table=new NpgsqlCommandBuilder().QuoteIdentifier(fact.Target.Table);
                await using var q=new NpgsqlCommand($"SELECT COUNT(*),COUNT(DISTINCT {Output("INVOICE_ID")}),SUM({Output("AMOUNT")}) FROM {wh}.{table}",destination);
                await using var reader=await q.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync(),"published data");
                Assert.Equal(round==0?3L:4L,reader.GetInt64(0));
                Assert.Equal(reader.GetInt64(0),reader.GetInt64(1));
                Assert.Equal(round==0?14.25m:19.50m,reader.GetDecimal(2));
                await reader.CloseAsync();
                var sourceRows=await ReadInvoices(input,$"SELECT INVOICE_ID,REGION_REF,AMOUNT FROM {owner}.{ledger} ORDER BY 1");
                var loadedRows=await ReadInvoices(destination,$"SELECT {Output("INVOICE_ID")},{Output("REGION_REF")},{Output("AMOUNT")} FROM {wh}.{table} ORDER BY 1");
                var expected=new List<Invoice> {new(11,1,round==0?12.50m:13.50m),new(12,1,-2m),new(13,2,3.75m)};
                if(round>0) expected.Add(new(14,2,4.25m));
                Assert.True(sourceRows.SequenceEqual(expected) && loadedRows.SequenceEqual(expected),"every source and destination invoice matches the independent oracle");
                snapshots.Add(new {Round=round,Expected=expected,Source=sourceRows,Destination=loadedRows});
            }
            retained=await SaveEvidence(provider,new {Destination=wh,SourceTables=new[]{owner+"."+lookup,owner+"."+ledger},SourceRows=5,
                Manifests=manifests,Rounds=snapshots,DurationMs=watch.ElapsedMilliseconds,ProcessPeakBytes=Process.GetCurrentProcess().PeakWorkingSet64},pipelines);
            Console.WriteLine($"        {provider} to PostgreSQL; tables=2 initialRows=5 declaredEdges=1; initial=3/14.25 updated=4/19.50 replay=4/19.50 designs={pipelines.Count} elapsedMs={watch.ElapsedMilliseconds} processPeak={Process.GetCurrentProcess().PeakWorkingSet64}");
        }
        finally
        {
            foreach(var t in created.AsEnumerable().Reverse()) await Execute(input,$"DROP TABLE {owner}.{t}");
            if(!retained) await Execute(destination,$"DROP SCHEMA {wh} CASCADE");
        }
    }
}
