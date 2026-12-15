using DataEngineering.Application;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

internal static class ReactDesignerAcceptance
{
    public static async Task ReviewedBusinessEvidence()
    {
        using var h = await Harness.CreateAsync();
        var conn = await h.Connections.SaveAsync(Harness.Sql("Review model source", Guid.NewGuid().ToString("N")));
        var entity = new ModelEntity { ConnectionId=conn.Id, ObjectPath="events", FriendlyName="Original", Grain="One row",
            Role=EntityRole.Staging, AiRole=EntityRole.Fact, AiName="Unreviewed", AiGrain="Unreviewed grain", AiConfidence=.99 };
        var persisted = new DataModel { OwnerId=h.Accessor.UserId!.Value, OwnerName="admin", Name="Review baseline", Entities=[entity] };
        await h.Get<IModelRepository>().SaveAsync(persisted, default);
        var models=h.Get<ModelAppService>();
        var draft = await models.GetAsync(persisted.Id);
        var originalRevision=draft.UpdatedAt;
        draft.Entities[0].FriendlyName="Reviewed control";
        draft.Entities[0].Grain="One reviewed decision";
        draft.Entities[0].Role=EntityRole.Dimension;
        var saved=await models.SaveDesignAsync(draft,expectedRevision:originalRevision);
        await Assert.Throws<ValidationException>(()=>models.SaveDesignAsync(draft,expectedRevision:originalRevision));
        await models.ApplyAiSuggestionsAsync(saved.Id,.70,reviewedRevision:saved.UpdatedAt);
        var current=(await models.GetAsync(saved.Id)).Entities.Single();
        Assert.True(current.BusinessNameReviewed && current.RoleReviewed && current.GrainReviewed, "review provenance");
        Assert.True(current.FriendlyName=="Reviewed control" && current.Role==EntityRole.Dimension && current.Grain=="One reviewed decision", "later recommendation application respects human review");
    }

    public static async Task SourceProjectBoundary()
    {
        using var h = await Harness.CreateAsync();
        var conn=await h.Connections.SaveAsync(Harness.Sql("Restricted source",Guid.NewGuid().ToString("N")));
        var repo=h.Get<IConnectionRepository>();
        var privateSource=(await repo.GetAsync(conn.Id,default))!;
        privateSource.ProjectId=Guid.NewGuid();
        await repo.SaveAsync(privateSource,default);
        var profile=new ObjectProfile {ConnectionId=conn.Id,ObjectPath="journal",ProfiledBy="admin"};
        await h.Get<IProfileStore>().SaveAsync(profile,new Dictionary<string,ulong[]>(),default);
        var model=new DataModel {Name="Restricted financial definition",OwnerId=h.Accessor.UserId!.Value,
            Entities=[new ModelEntity {ConnectionId=conn.Id,ObjectPath=profile.ObjectPath,ProfileId=profile.Id}]};
        await h.Get<IModelRepository>().SaveAsync(model,default);
        await h.As(AppRole.Viewer);
        var models=h.Get<ModelAppService>(); var profiles=h.Get<ProfilingAppService>();
        Assert.True(!(await models.ListAsync()).Any(m=>m.Id==model.Id),"catalog excludes inaccessible model");
        Assert.True(!(await profiles.ListAsync()).Any(p=>p.Id==profile.Id),"catalog excludes inaccessible profile");
        await Assert.Throws<NotFoundException>(()=>models.GetAsync(model.Id));
        await Assert.Throws<NotFoundException>(()=>profiles.GetAsync(profile.Id));
    }

    public static async Task MaskDerivedOutput()
    {
        using var h=await Harness.CreateAsync();
        var conn=await h.Connections.SaveAsync(Harness.Sql("Masking source",Guid.NewGuid().ToString("N")));
        var pipeline=new PipelineDefinition {Source=new(){ConnectionId=conn.Id,ObjectPath="contacts"},
            Columns=[new(){SourceName="email",TargetName="email_address"}]};
        var preview=new OutputPreview([new FlowColumn("Copy",ColumnType.Text(),true,["email"],["derive"]),
            new FlowColumn("Quantity",ColumnType.Text(),false,["count"],[])],[["customer@example.invalid",42]],[],[],1);
        await h.As(AppRole.Viewer);
        var (masked,names)=await h.Get<SensitiveDataService>().ApplyAsync(pipeline,preview);
        Assert.True(names.SequenceEqual(["Copy"]),"derived source lineage determines masking");
        Assert.True(!Equals(masked.Rows[0][0],preview.Rows[0][0]),"output values are masked");
        Assert.True(Equals(masked.Rows[0][1],42),"unrelated measure remains visible");
        Assert.True(Equals(preview.Rows[0][0],"customer@example.invalid"),"preview input is immutable");
        pipeline.Source.Query = "SELECT email AS alias, count AS amount FROM contacts";
        var (queryPreview, queryNames) = await h.Get<SensitiveDataService>().ApplyAsync(pipeline,preview);
        Assert.True(queryNames.SequenceEqual(["Copy", "Quantity"]), "opaque SQL projection has no verified safe lineage");
        Assert.True(!Equals(queryPreview.Rows[0][1],42), "unproven SQL aliases stay masked for viewers");
    }
}

