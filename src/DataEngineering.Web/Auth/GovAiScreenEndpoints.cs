using DataEngineering.Application;
using DataEngineering.Application.GenAi;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Web.Auth;

internal static class GovAiScreenEndpoints
{
    internal sealed record ProfileInput(Guid? Id,string Name,string Endpoint,string Model,string EmbeddingModel,int TimeoutSeconds,
        decimal InputPricePer1M,decimal OutputPricePer1M,long MonthlyTokenBudget,string? NewKey,bool ClearKey);
    internal sealed record Selection(Guid Id);
    internal sealed record Redaction(bool Enabled);
    static object Profile(LlmSettings p,bool hasKey) => new {
        id=(p as LlmProfile)?.Id, name=(p as LlmProfile)?.Name??"Default",p.Endpoint,p.Model,p.EmbeddingModel,
        p.TimeoutSeconds,p.InputPricePer1M,p.OutputPricePer1M,p.MonthlyTokenBudget,hasKey
    };
    static LlmProfile Validate(ProfileInput input)
    {
        if(!Uri.TryCreate(input.Endpoint,UriKind.Absolute,out var uri)||!OnPremisesLlmTransport.IsAuthorized(uri)||
            uri.Query.Length!=0||uri.Fragment.Length!=0)
            throw new ValidationException("Choose the authorized GovAI HTTPS endpoint.");
        return new LlmProfile{Id=input.Id??Guid.Empty,Name=input.Name.Trim(),Endpoint=uri.AbsoluteUri,Model=input.Model.Trim(),
            Provider=LlmProviders.OpenAi,EmbeddingModel=input.EmbeddingModel.Trim(),TimeoutSeconds=input.TimeoutSeconds,
            InputPricePer1M=input.InputPricePer1M,OutputPricePer1M=input.OutputPricePer1M,MonthlyTokenBudget=input.MonthlyTokenBudget};
    }
    public static void MapGovAiScreens(this RouteGroupBuilder api)
    {
        var admin=api.MapGroup("/admin/ai").RequireAuthorization(p=>p.RequireRole("Administrator"));
        admin.MapGet("/usage",(int? days,AiUsageService service,CancellationToken ct)=>service.SummaryAsync(Math.Clamp(days??30,1,90),ct));
        admin.MapGet("/settings",async(SettingsAppService service,CancellationToken ct)=>{
            var v=await service.GetAsync(ct);
            var keys=(v.ProfilesWithKey??[]).ToHashSet();
            return Results.Ok(new {main=Profile(v.Settings.Llm,v.HasLlmApiKey),profiles=v.Settings.LlmProfiles.Select(p=>Profile(p,keys.Contains(p.Id))),
                v.Settings.WarehouseProfileId,redact=v.Settings.GenAi.RedactPii});
        });
        admin.MapPost("/settings",async(ProfileInput input,SettingsAppService service,CancellationToken ct)=>{
            var p=Validate(input);
            if(!p.Model.Equals("qwen4-35b-a3b",StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("The approved general-purpose model is qwen4-35b-a3b.");
            await service.SaveLlmAsync(p,input.NewKey,input.ClearKey,ct);
            return Results.NoContent();
        });
        admin.MapPost("/profiles",async(ProfileInput input,SettingsAppService service,CancellationToken ct)=>{
            var p=Validate(input);
            if(input.Id is {} id&&(await service.GetAsync(ct)).Settings.WarehouseProfileId==id&&
               !p.Model.Equals("deepseek-v4.1-flash",StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("The active warehouse model must remain deepseek-v4.1-flash.");
            var saved=await service.SaveLlmProfileAsync(p,input.NewKey,input.ClearKey,ct);return Results.Ok(new {saved.Id});
        });
        admin.MapDelete("/profiles/{id:guid}",async(Guid id,SettingsAppService service,CancellationToken ct)=>
        {await service.DeleteLlmProfileAsync(id,ct);return Results.NoContent();});
        admin.MapPost("/warehouse",async(Selection input,SettingsAppService service,CancellationToken ct)=>{
            var view=await service.GetAsync(ct);
            var profile=view.Settings.LlmProfiles.FirstOrDefault(p=>p.Id==input.Id);
            if(profile is null||!profile.Model.Equals("deepseek-v4.1-flash",StringComparison.OrdinalIgnoreCase)||
               !Uri.TryCreate(profile.Endpoint,UriKind.Absolute,out var uri)||!OnPremisesLlmTransport.IsAuthorized(uri))
                throw new ValidationException("Choose an authorized GovAI profile for deepseek-v4.1-flash.");
            await service.SetWarehouseProfileAsync(input.Id,ct);return Results.NoContent();
        });
        admin.MapPost("/redaction",async(Redaction input,SettingsAppService service,CancellationToken ct)=>
        {await service.SaveGenAiAsync(new GenAiSettings{RedactPii=input.Enabled},ct);return Results.NoContent();});
        admin.MapPost("/test",async(Guid? id,SettingsAppService service,CancellationToken ct)=>{
            var r=id is {} key?await service.TestLlmProfileAsync(key,ct):await service.TestLlmAsync(ct);
            return Results.Ok(new {r.Success,r.Message,milliseconds=r.Elapsed.TotalMilliseconds});
        });
    }
}
