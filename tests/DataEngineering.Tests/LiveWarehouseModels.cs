using System.Text.Json;
using System.Text.Json.Serialization;
using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Modeling;
using DataEngineering.Domain;


internal static class LiveWarehouseModels
{
    public static async Task Compare()
    {
        var database = Environment.GetEnvironmentVariable("DAXORA_MODEL_BENCH_DATABASE");
        if (database is null) { TestCoverage.Omit("Dedicated model benchmark database unavailable."); return; }
        if (!database.StartsWith("daxora_modelbench_", StringComparison.Ordinal))
            throw new InvalidOperationException("A dedicated synthetic benchmark database is required.");
        var modelId = Environment.GetEnvironmentVariable("LLM_EVAL_MODEL") ?? throw new InvalidOperationException("Model ID required.");
        var outDir = Environment.GetEnvironmentVariable("LLM_EVAL_OUT") ?? throw new InvalidOperationException("Evidence directory required.");
        var port = Environment.GetEnvironmentVariable("DAXORA_PHASE2_PG_PORT")!;
        var password = Environment.GetEnvironmentVariable("PGPASSWORD");
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var old = Harness.RealLlm;
        Harness.RealLlm = true;
        try
        {
            using var h = await Harness.CreateAsync();
            await h.As(AppRole.Administrator);
            var admin = h.Get<DataEngineering.Application.Platform.SettingsAppService>();
            var profile = await admin.SaveLlmProfileAsync(new LlmProfile {
                Name="Synthetic warehouse benchmark", Endpoint="https://llmapi.govai.ae/chat/completions", Model=modelId, TimeoutSeconds=150
            },Environment.GetEnvironmentVariable("ReportStudio__Ai__ApiKey"),false);
            await admin.SetWarehouseProfileAsync(profile.Id);
            Assert.Equal(profile.Id, (await admin.GetAsync()).Settings.WarehouseProfileId!.Value);
            await Assert.Throws<ValidationException>(() => admin.DeleteLlmProfileAsync(profile.Id));
            await h.As(AppRole.DataEngineer);
            var conn = await h.Connections.SaveAsync(new ConnectionInput { Name = "Synthetic evaluation", ConnectorKey = "postgresql",
                Role = ConnectionRole.Source, NewSecret = password, Settings = new() { ["host"]="127.0.0.1",["port"]=port,
                ["database"]=database,["username"]="daxora",["ssl"]="Disable" } });
            var service = h.Get<ModelAppService>();
            foreach (var (schema, tables) in new[] { ("royalty",new[]{"work","statement","allocation"}),
                     ("reservoir",new[]{"vessel","level"}),("claims",new[]{"policy","settlement","review"}) })
            {
                var purpose = schema switch {
                    "royalty" => "Analyze signed recognized royalty statements separately from allocation detail.",
                    "reservoir" => "Report total volume across vessels on one observation date. Revisions replace the site, tag and day observation.",
                    _ => "Report signed settlements including unresolved policy references. Reviews are not financial events."
                };
                var model = await service.CreateAsync(schema, purpose, tables.Select(t => new ObjectRef(conn.Id,conn.Name,schema+"."+t)).ToList(),null,true);
                var baseline = model.Entities.Select(e => new { e.ObjectPath,e.Role,e.Grain, Columns=e.Columns.Select(c=>new{c.SourceName,c.FriendlyName,c.Semantic,c.Aggregation}) }).ToArray();
                var ai = await service.AnalyzeWithAiAsync(model.Id,includeSampleValues:false);
                var evidence = new { Baseline = baseline, Relationships=model.Relationships.Select(r=>new { From=model.Entities.Single(e=>e.Id==r.FromEntityId).ObjectPath, To=model.Entities.Single(e=>e.Id==r.ToEntityId).ObjectPath }), Analysis=ai };
                await File.WriteAllTextAsync(Path.Combine(outDir,"analyzer-"+modelId.Split('/')[^1]+"-"+schema+".json"),JsonSerializer.Serialize(evidence,json));
                Assert.True(ai.Tables.Count>0,"Live analyzer returned table recommendations.");
            }
        }
        finally { Harness.RealLlm = old; }
    }
}
