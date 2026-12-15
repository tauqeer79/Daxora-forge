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
            }
            Console.WriteLine($"        {provider} to PostgreSQL; tables=2 initialRows=5 declaredEdges=1; initial=3/14.25 updated=4/19.50 replay=4/19.50 designs={pipelines.Count} elapsedMs={watch.ElapsedMilliseconds} processPeak={Process.GetCurrentProcess().PeakWorkingSet64}");
        }
        finally
        {
            foreach(var t in created.AsEnumerable().Reverse()) await Execute(input,$"DROP TABLE {owner}.{t}");
            await Execute(destination,$"DROP SCHEMA {wh} CASCADE");
        }
    }
}
