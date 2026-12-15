using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Sql;
using Npgsql;

internal static class PostgresDiscoveryTests
{
    public static async Task OrderedCatalog()
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL fixture unavailable");
            return;
        }
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var context = new ConnectorContext(new Dictionary<string,string> {
            ["host"]="127.0.0.1", ["port"]=port, ["database"]="postgres", ["username"]="daxora", ["ssl"]="Disable"
        }, password, TimeSpan.FromSeconds(30));
        var schema = "p2_" + Guid.NewGuid().ToString("N");
        var settings = new NpgsqlConnectionStringBuilder { Host="127.0.0.1", Port=int.Parse(port), Database="postgres", Username="daxora", Password=password };
        await using var db = new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            CREATE SCHEMA {schema};
            CREATE TABLE {schema}.account (region int, ledger int, code int, balance numeric(18,4), PRIMARY KEY (code,region,ledger));
            COMMENT ON COLUMN {schema}.account.balance IS 'Closing balance';
            CREATE TABLE {schema}.entry (r int,l int,c int, FOREIGN KEY (c,r,l) REFERENCES {schema}.account(code,region,ledger));
            INSERT INTO {schema}.account VALUES (1,2,3,99.25);
            INSERT INTO {schema}.entry VALUES (1,2,3),(1,2,3),(NULL,2,3);
            """;
        await cmd.ExecuteNonQueryAsync();
        try
        {
            var connector = new PostgresConnector();
            var parent = await connector.ReadDeclaredSchemaAsync(context, schema+".account", default);
            var child = await connector.ReadDeclaredSchemaAsync(context, schema+".entry", default);
            Assert.Equal("code,region,ledger",string.Join(",",parent!.PrimaryColumns()));
            var amount = parent.Columns.Single(c => c.Name=="balance");
            Assert.Equal("Closing balance",amount.Description);
            Assert.Equal(4,amount.Scale);
            var edge = child!.ForeignKeys.Single();
            Assert.Equal(schema+".account",edge.TargetPath);
            Assert.Equal("c/code,r/region,l/ledger",string.Join(",",edge.Columns.Select(c=>c.Source+"/"+c.Target)));
            var evidence = await connector.MeasureAsync(context,schema+".entry",edge,default);
            Assert.Equal(2L,evidence!.ComparedRows);
            Assert.Equal(1L,evidence.NullRows);
            Assert.Equal(1L,evidence.MatchedTuples);
            Assert.False(evidence.SourceUnique,"repeated transactions");
            Assert.False(edge.Untrusted,"validated foreign key");

            if (db.PostgreSqlVersion.Major >= 18)
            {
                cmd.CommandText = $"CREATE TABLE {schema}.pending (r int, l int, c int, FOREIGN KEY (c,r,l) REFERENCES {schema}.account(code,region,ledger) NOT ENFORCED)";
                await cmd.ExecuteNonQueryAsync();
                var pending = await connector.ReadDeclaredSchemaAsync(context, schema+".pending", default);
                var inactive = pending!.ForeignKeys.Single();
                Assert.True(inactive.Disabled, "unenforced foreign key must be identified");
                Assert.True(await connector.MeasureAsync(context, schema+".pending", inactive, default) is null,
                    "unenforced declaration cannot establish a relationship");
            }

            // Three differently named source columns have overlapping scalar domains; only whole tuples count.
            cmd.CommandText = $"""
                CREATE TABLE {schema}.locator (section int, lane int, bay int, PRIMARY KEY (lane, bay, section));
                INSERT INTO {schema}.locator SELECT 100+s,200+l,300+b FROM generate_series(1,3) s, generate_series(1,3) l, generate_series(1,3) b WHERE s+l+b<>9;
                CREATE TABLE {schema}.visit (a int,b int,c int);
                INSERT INTO {schema}.visit SELECT section,lane,bay FROM {schema}.locator;
                INSERT INTO {schema}.visit VALUES (103,203,303),(103,203,303);
                """;
            await cmd.ExecuteNonQueryAsync();
            using var harness=await Harness.CreateAsync();
            await harness.As(DataEngineering.Domain.AppRole.Administrator);
            var entry=await harness.Connections.SaveAsync(new DataEngineering.Application.Connections.ConnectionInput {
                Name="three-part locator",ConnectorKey="postgresql",NewSecret=password,Role=DataEngineering.Domain.ConnectionRole.Source,
                Settings=context.Settings.ToDictionary(k=>k.Key,k=>k.Value) });
            var models=harness.Get<DataEngineering.Application.Modeling.ModelAppService>();
            var model=await models.CreateAsync("Unlabeled tuple","",new[] {"locator","visit"}.Select(t=>new DataEngineering.Application.Modeling.ObjectRef(entry.Id,"source",schema+"."+t)).ToArray(),null,true);
            var inferred=model.CompositeCandidates.Single(c=>c.Columns.Count==3);
            Assert.True(inferred.DeclaredConstraint is null,"inferred from full data");
            Assert.Equal("b/lane,c/bay,a/section",string.Join(",",inferred.Columns.Select(c=>c.Source+"/"+c.Target)));
            Assert.Equal(27L,inferred.DistinctTuples);
            Assert.Equal(26L,inferred.MatchedTuples);
            Assert.Equal(2L,inferred.OrphanRows!.Value);
            await Assert.Throws<DataEngineering.Application.ValidationException>(()=>models.DecideCompositeAsync(model.Id,inferred,true));
            // Compare reflection against the same independently declared keys as the native adapter.
            using var comparisonDb = new NpgsqlConnection(settings.ConnectionString);
            cmd.CommandText=$"""
                CREATE TABLE {schema}.unit(unit_id int PRIMARY KEY, parent_id int REFERENCES {schema}.unit, name text);
                INSERT INTO {schema}.unit VALUES(1,NULL,'Root'),(2,1,'North'),(3,1,'South'),(4,2,'Purchasing'),(5,2,'Stores'),(6,3,'Marine'),(7,3,'Fleet');
                """;
            await cmd.ExecuteNonQueryAsync();
            var hierarchy=await models.CreateAsync("Organization","",[
                new DataEngineering.Application.Modeling.ObjectRef(entry.Id,entry.Name,schema+".unit")],null,true);
            var recursive=hierarchy.Relationships.Single(r=>r.FromEntityId==r.ToEntityId);
            Assert.Equal("parent_id",recursive.FromColumn);
            Assert.Equal("unit_id",recursive.ToColumn);
            Assert.Equal(6L,recursive.Evidence!.ComparedRows);
            Assert.Equal(1L,recursive.Evidence.NullRows);
            Assert.Equal(0L,recursive.Evidence.OrphanRows);
            Assert.True((await models.DecideAsync(hierarchy.Id,recursive.Id,true,null)).Accepted,"verified organizational hierarchy");
            Console.WriteLine("        Self-reference: 6 reporting lines, one root, 0 orphan rows.");
            using var reflection = new DatabaseSchemaReader.DatabaseReader(comparisonDb,
                DatabaseSchemaReader.DataSchema.SqlType.PostgreSql) { Owner = schema, CommandTimeout = 30 };
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var reflectedParent = reflection.Table("account", default);
            var reflectedChild = reflection.Table("entry", default);
            Console.WriteLine($"        DatabaseSchemaReader two-table reflection: {timer.ElapsedMilliseconds} ms");
            Assert.Equal("code,region,ledger", string.Join(",", reflectedParent.PrimaryKey.Columns));
            Assert.Equal("c,r,l", string.Join(",", reflectedChild.ForeignKeys.Single().Columns));
            Assert.Equal("account", reflectedChild.ForeignKeys.Single().RefersToTable);
        }
        finally
        {
            cmd.CommandText = $"DROP SCHEMA {schema} CASCADE";
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
