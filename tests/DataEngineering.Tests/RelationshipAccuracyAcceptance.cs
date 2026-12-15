using System.Diagnostics;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Domain;
using Npgsql;

internal static class RelationshipAccuracyAcceptance
{
    public static async Task CappedParent()
    {
        var port=Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT");
        if (port is null || Environment.GetEnvironmentVariable("DAXORA_LARGE_KEYS")!="1")
        { TestCoverage.Omit("Large private PostgreSQL key fixture unavailable"); return; }
        var timer=Stopwatch.StartNew();
        var secret=Environment.GetEnvironmentVariable("PGPASSWORD");
        var cs=new NpgsqlConnectionStringBuilder {Host="127.0.0.1",Port=int.Parse(port),Username="daxora",Database="postgres",Password=secret,CommandTimeout=180};
        await using var db=new NpgsqlConnection(cs.ConnectionString);
        await db.OpenAsync();
        var schema="keycap_"+Guid.NewGuid().ToString("N")[..10];
        async Task Execute(string sql) {await using var cmd=new NpgsqlCommand(sql,db);await cmd.ExecuteNonQueryAsync();}
        await Execute($"CREATE SCHEMA {schema}");
        try
        {
            var n=DataEngineering.Profiling.ProfileEngine.DistinctCap+5;
            await Execute($"""
                CREATE TABLE {schema}.catalog(sequence_no INTEGER PRIMARY KEY);
                INSERT INTO {schema}.catalog SELECT n FROM generate_series(1,{n}) n;
                CREATE TABLE {schema}.journal(ticket INTEGER);
                INSERT INTO {schema}.journal SELECT {n}-n FROM generate_series(1,25) n CROSS JOIN generate_series(1,3);
                INSERT INTO {schema}.journal VALUES({n+5}),({n+5}),(NULL);
                """);
            using var h=await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var conn=await h.Connections.SaveAsync(new ConnectionInput {Name="Key volume",ConnectorKey="postgresql",Role=ConnectionRole.Source,NewSecret=secret,
                Settings=new(){["host"]="127.0.0.1",["port"]=port,["database"]="postgres",["username"]="daxora",["ssl"]="Disable"}});
            var model=await h.Get<ModelAppService>().CreateAsync("Key volume","",new[]{"catalog","journal"}.Select(t=>new ObjectRef(conn.Id,conn.Name,schema+"."+t)).ToList(),null,true);
            var parent=model.Entities.Single(e=>e.ObjectPath==schema+".catalog");
            var evidence=(await h.Get<ProfilingAppService>().GetAsync(parent.ProfileId)).Columns.Single();
            Assert.True(evidence.DistinctCapped && !evidence.HasValueSet,"cap genuinely reached");
            var link=model.Relationships.Single(r=>r.ToEntityId==parent.Id && r.FromColumn=="ticket" && r.ToColumn=="sequence_no");
            Assert.True(link.Status==RelationshipStatus.Proposed && link.Evidence?.Exact==true && link.Evidence.DeclaredConstraint is null,"unapproved, database verified");
            Assert.Equal(25L,link.Evidence!.Matched);
            Assert.Equal(26L,link.Evidence.FromDistinct);
            Assert.Equal(2L,link.Evidence.OrphanRows);
            Assert.Equal(1L,link.Evidence.NullRows);
            Assert.Equal(Cardinality.ManyToOne,link.Evidence.Cardinality);
            var sampled=await h.Get<ModelAppService>().CreateAsync("Sampled key volume","",new[]{"catalog","journal"}.Select(t=>new ObjectRef(conn.Id,conn.Name,schema+"."+t)).ToList(),100,true);
            var sampledParent=sampled.Entities.Single(e=>e.ObjectPath==schema+".catalog");
            Assert.True(!(await h.Get<ProfilingAppService>().GetAsync(sampledParent.ProfileId)).IsComplete,"parent genuinely sampled");
            var checkedLink=sampled.Relationships.Single(r=>r.ToEntityId==sampledParent.Id && r.FromColumn=="ticket" && r.ToColumn=="sequence_no");
            Assert.True(checkedLink.Evidence?.Exact==true && checkedLink.Status==RelationshipStatus.Proposed,"database check beyond the disjoint samples");
            Assert.Equal(25L,checkedLink.Evidence!.Matched);
            Assert.Equal(2L,checkedLink.Evidence.OrphanRows);
            Console.WriteLine($"        declared parent rows={n}, source rows=78, matched distinct=25/26, orphan rows=2, null rows=1, false positives=0, missing=0, elapsedMs={timer.ElapsedMilliseconds}");
        }
        finally {await Execute($"DROP SCHEMA {schema} CASCADE");}
    }
    public static async Task Measure(int seed)
    {
        if (Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT") is not { } port)
        {
            TestCoverage.Omit("Private PostgreSQL relationship fixture unavailable");
            return;
        }
        var random = new Random(seed);
        var width=2+random.Next(5);
        var prefix=50+random.Next(5000);
        var repeats=random.Next(2,8);
        var timer=Stopwatch.StartNew();
        var password=Environment.GetEnvironmentVariable("PGPASSWORD");
        var settings=new NpgsqlConnectionStringBuilder {Host="127.0.0.1",Port=int.Parse(port),Database="postgres",Username="daxora",Password=password};
        await using var db=new NpgsqlConnection(settings.ConnectionString);
        await db.OpenAsync();
        var schema="truth_"+Guid.NewGuid().ToString("N")[..12];
        async Task Execute(string sql) { await using var cmd=new NpgsqlCommand(sql,db); await cmd.ExecuteNonQueryAsync(); }
        await Execute($"CREATE SCHEMA {schema}");
        try
        {
            var target=Enumerable.Range(0,width).Select(i=>$"part_{i}").ToArray();
            var source=Enumerable.Range(0,width).Select(i=>$"marker_{i}").ToArray();
            var keyOrder=Enumerable.Range(0,width).OrderBy(_=>random.Next()).ToArray();
            var sourceOrder=Enumerable.Range(0,width).OrderBy(_=>random.Next()).ToArray();
            var sourceForPart=Enumerable.Range(0,width).ToDictionary(i=>sourceOrder[i],i=>source[i]);
            var ddl=string.Join(",",target.Select(n=>n+" int"));
            var key=string.Join(",",keyOrder.Select(i=>target[i]));
            var positive=new List<int[]>();
            var negative=new List<int[]>();
            for(int cycle=0;cycle<6;cycle++)
                for(int offset=0;offset<7;offset++)
                {
                    var tuple=Enumerable.Range(0,width).Select(i=>prefix+i*100+(offset+(i+1)*cycle)%7).ToArray();
                    (cycle<3?positive:negative).Add(tuple);
                }
            static string Tuples(IEnumerable<int[]> tuples) => string.Join(",",tuples.Select(t=>"("+string.Join(",",t)+")"));
            var alternateKey = seed % 2 == 0;
            var constraint = alternateKey ? $"surrogate bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, UNIQUE({key})" : $"PRIMARY KEY({key})";
            foreach(var (name,data) in new[]{("account",positive),("parallel_register",negative)})
                await Execute($"CREATE TABLE {schema}.{name} ({ddl},{constraint}); INSERT INTO {schema}.{name} ({string.Join(",",target)}) VALUES {Tuples(data)}");
            await Execute($"CREATE TABLE {schema}.activity ({string.Join(",",source.Select(n=>n+" int"))})");
            var wrong=negative[random.Next(negative.Count)];
            var badRows=random.Next(1,6);
            var facts=Enumerable.Range(0,repeats).SelectMany(_=>positive).Concat(Enumerable.Repeat(wrong,badRows))
                .OrderBy(_=>random.Next()).Select(t=>sourceOrder.Select(i=>t[i]).ToArray());
            await Execute($"INSERT INTO {schema}.activity VALUES {Tuples(facts)}; INSERT INTO {schema}.activity DEFAULT VALUES");
            using var h=await Harness.CreateAsync();
            await h.As(AppRole.DataEngineer);
            var conn=await h.Connections.SaveAsync(new ConnectionInput {Name="Accuracy",ConnectorKey="postgresql",Role=ConnectionRole.Source,NewSecret=password,
                Settings=new(){["host"]="127.0.0.1",["port"]=port,["database"]="postgres",["username"]="daxora",["ssl"]="Disable"}});
            var objects=new[]{"activity","account","parallel_register"}.OrderBy(_=>random.Next()).Select(n=>new ObjectRef(conn.Id,conn.Name,schema+"."+n)).ToList();
            var model=await h.Get<ModelAppService>().CreateAsync("Accuracy","",objects,null,true);
            var expected=keyOrder.Select(i=>new ForeignKeyMember(sourceForPart[i],target[i])).ToArray();
            var candidates=model.CompositeCandidates.Where(c=>c.Source==schema+".activity" && c.Columns.Count==width).ToList();
            var correct=candidates.Where(c=>c.Target==schema+".account" && c.Columns.SequenceEqual(expected)).ToList();
            Assert.Equal(1,correct.Count);
            Assert.Equal(1,candidates.Count);
            var measured=correct.Single();
            Assert.Equal(21L,measured.MatchedTuples);
            Assert.Equal(22L,measured.DistinctTuples);
            Assert.Equal((long)badRows,measured.OrphanRows);
            Assert.Equal(1L,measured.NullRows);
            Assert.True(!measured.SourceUnique,"repeated transactions must survive");
            Console.WriteLine($"        seed={seed} width={width} tp=1 fp=0 fn=0 orphanRows={badRows} elapsedMs={timer.ElapsedMilliseconds}");
        }
        finally { await Execute($"DROP SCHEMA {schema} CASCADE"); }
    }
}
