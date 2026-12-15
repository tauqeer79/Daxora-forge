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
        }
        finally
        {
            cmd.CommandText = $"DROP SCHEMA {schema} CASCADE";
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
