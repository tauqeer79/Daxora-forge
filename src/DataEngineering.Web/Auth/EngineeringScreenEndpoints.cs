using System.Collections;
using DataEngineering.Application;
using DataEngineering.Application.Code;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static class EngineeringScreenEndpoints
{
    internal sealed record Position(string Id, double Dx, double Dy);
    internal sealed record Collapse(string[] Groups);
    internal sealed record Question(string Text, string? Selected);
    internal sealed record PrepareRequest(DateTimeOffset Revision, List<StepDefinition> Steps, int? Column, int? Row);
    internal sealed record PreparationAction(string Kind, string Column, string? Value, string? Replacement);
    internal sealed record GroupSource(Guid PipelineId,Guid? BranchId,DateTimeOffset Revision,Guid[] Steps,string Name,string Description, Guid? GroupId = null, DateTimeOffset? GroupRevision = null);
    internal sealed record GroupEdit(string Name, string Description);
    internal sealed record NotebookInput(Guid ConnectionId, string ObjectPath);
    internal static void MapEngineeringScreens(this RouteGroupBuilder api)
    {
        api.MapGet("/engineering/discovery", async (HttpContext http, ConnectionAppService connections,CancellationToken ct) =>
            Results.Ok(new {
                canDiscover=http.User.Can(Permission.TestConnections),
                items=(await connections.ListSourcesAsync(ct)).Select(c=>new {c.Id,c.Name,c.ConnectorKey,c.ConnectorName,c.OwnerName,
                    capabilities=c.Capabilities.ToString(),canPreview=c.Capabilities.HasFlag(DataEngineering.Connectors.Abstractions.ConnectorCapabilities.Read),
                    fileName=c.Settings.GetValueOrDefault("originalName"),uploadedAt=c.Settings.GetValueOrDefault("uploadedAt")})
            }));
        api.MapGet("/engineering/discovery/{id:guid}/preview", async (Guid id, string path, PipelineAppService pipelines, SensitiveDataService masking, CancellationToken ct) =>
        {
            var (result, masked)=await masking.ApplyAsync(id,path,await pipelines.PreviewAsync(id,path,ct),ct);
            return Results.Ok(new {columns=result.Columns.Select(c=>new {c.Name,type=c.Type.ToString()}),result.Rows,masked});
        });
        api.MapGet("/engineering/catalog", async (CatalogAppService catalog, SettingsAppService settings, HttpContext http, CancellationToken ct) =>
        {
            var scheme=(await settings.BrandingAsync(ct)).ClassificationScheme;
            var items=await catalog.ListAsync(ct);
            return Results.Ok(new {canManage=http.User.Can(Permission.ManageCatalog),classifications=Enum.GetValues<DataClassification>().Select(c=>ClassificationLabels.Label(c,scheme)),
                items=items.Select(i=>new {i.Key,i.ConnectionId,i.ConnectionName,i.ConnectorKey,i.ObjectPath,i.Name,description=i.Entry?.Description,tags=i.Entry?.Tags,
                    classification=(int)(i.Entry?.Classification??DataClassification.Unclassified),certified=i.Entry?.Certified??false,columns=i.Columns.Count,
                    i.SensitiveColumns,usedBy=i.UsedBy.Count,i.Freshness,i.Health.QualityScore,profiled=i.Profile?.ProfiledAt})});
        });
        api.MapPost("/engineering/catalog/{connection:guid}/scan", async (Guid connection, CatalogAppService catalog, CancellationToken ct) =>
            Results.Ok(new {registered=await catalog.ScanAsync(connection,ct)}));
        api.MapGet("/engineering/catalog/{connection:guid}/item", async (Guid connection,string path,CatalogAppService catalog,SettingsAppService settings,HttpContext http,CancellationToken ct) =>
        {
            var i=await catalog.GetAsync(connection,path,ct);
            if(i is null)return Results.NotFound();
            var scheme=(await settings.BrandingAsync(ct)).ClassificationScheme;
            return Results.Ok(new {i.Name,i.ObjectPath,i.ConnectionName,i.ConnectionId,profileId=i.Profile?.Id,i.Freshness,i.Entry,i.Health,
                classifications=Enum.GetValues<DataClassification>().Select(c=>ClassificationLabels.Label(c,scheme)),canManage=http.User.Can(Permission.ManageCatalog),
                columns=i.Columns,usages=i.UsedBy.Select(u=>new {u.Pipeline.Id,u.Pipeline.Name,usage=u.Usage.ToString()})});
        });
        api.MapPut("/engineering/catalog/{connection:guid}/item",async (Guid connection,string path,CatalogEdit edit,CatalogAppService catalog,CancellationToken ct) =>
        {
            if(await catalog.GetAsync(connection,path,ct) is null)return Results.NotFound();
            await catalog.SaveAsync(connection,path,edit,ct);
            return Results.NoContent();
        });
        api.MapPost("/engineering/catalog/{connection:guid}/item/{operation}",async (Guid connection,string path,string operation,CatalogAppService catalog,CancellationToken ct) =>
        {
            if(await catalog.GetAsync(connection,path,ct) is null)return Results.NotFound();
            switch(operation){
                case "columns":await catalog.RefreshColumnsAsync(connection,path,ct);break;
                case "draft":await catalog.DraftDescriptionsAsync(connection,path,ct);break;
                case "publish":case "discard":await catalog.ResolveDraftAsync(connection,path,operation=="publish",ct);break;
                default:return Results.NotFound();
            }
            return Results.NoContent();
        });
        api.MapGet("/engineering/groups",async (StepGroupService groups,HttpContext http,CancellationToken ct)=>
            Results.Ok(new {canEdit=http.User.Can(Permission.ManagePipelines),items=(await groups.ListAsync(ct)).Select(g=>new {g.Id,g.Name,g.Description,g.Version,g.UpdatedAt,g.UpdatedBy,steps=g.Steps.Select(s=>new {s.Name,kind=s.Kind.ToString(),detail=s.Describe()})})}));
        api.MapPost("/engineering/groups",async(GroupSource input,StepGroupService groups,PipelineAppService pipelines,CancellationToken ct)=>{
            var d=await pipelines.GetAsync(input.PipelineId,ct);
            if(d.UpdatedAt!=input.Revision)return Results.Conflict("Reload the pipeline before copying its steps.");
            var line=input.BranchId is {} lane ? d.Branches.SingleOrDefault(b=>b.Id==lane)?.Steps : d.Steps;
            if(line is null)return Results.NotFound();
            var ids=input.Steps.ToHashSet();
            var selected=line.Where(s=>ids.Contains(s.Id)).ToList();
            if(selected.Count==0||selected.Count!=ids.Count)return Results.BadRequest("Select saved steps in the same branch.");
            var template=input.GroupId is {} groupId ? await groups.GetAsync(groupId,ct) : new StepGroup {ProjectId=d.ProjectId};
            if(input.GroupId.HasValue && (template.UpdatedAt!=input.GroupRevision || template.ProjectId!=d.ProjectId)) return Results.Conflict("Reload the group and select a pipeline in its project.");
            template.Name=input.Name; template.Description=input.Description; template.Steps=selected;
            var g=await groups.SaveAsync(template,ct);
            return Results.Ok(new {g.Id,g.Version});
        });
        api.MapGet("/engineering/groups/{id:guid}/instantiate",async(Guid id,StepGroupService groups,CancellationToken ct)=>
            Results.Ok(StepGroupService.Instantiate(await groups.GetAsync(id,ct))));
        api.MapGet("/engineering/groups/{id:guid}/usage",async (Guid id,StepGroupService groups,CancellationToken ct)=>Results.Ok(await groups.UsagesAsync(id,ct)));
        api.MapPut("/engineering/groups/{id:guid}",async(Guid id,GroupEdit edit,StepGroupService groups,CancellationToken ct)=>{
            var group=await groups.GetAsync(id,ct);group.Name=edit.Name;group.Description=edit.Description;await groups.SaveAsync(group,ct);return Results.NoContent();
        });
        api.MapDelete("/engineering/groups/{id:guid}",async(Guid id,StepGroupService groups,CancellationToken ct)=>{await groups.DeleteAsync(id,ct);return Results.NoContent();});
        api.MapPost("/engineering/groups/{id:guid}/update",async(Guid id,StepGroupService groups,CancellationToken ct)=>Results.Ok(await groups.UpdatePipelinesAsync(id,ct:ct)));

        api.MapGet("/engineering/library",async(CodeLibraryService library,HttpContext http,CancellationToken ct)=>Results.Ok(new {
            canEdit=http.User.Can(Permission.ManagePipelines),items=await library.ListAsync(ct:ct),languages=Enum.GetNames<CodeLanguage>(),templates=CodeLibraryTemplates.Templates}));
        api.MapPost("/engineering/library",async(CodeSnippet input,CodeLibraryService library,CancellationToken ct)=>{
            input.Id=Guid.NewGuid();return Results.Ok(await library.SaveAsync(input,ct));
        });
        api.MapPut("/engineering/library/{id:guid}",async(Guid id,CodeSnippet input,CodeLibraryService library,CancellationToken ct)=>{
            if(input.Id!=id)return Results.BadRequest("Snippet identifier mismatch.");
            var previous=await library.GetAsync(id,ct);input.ProjectId=previous.ProjectId;
            return Results.Ok(await library.SaveAsync(input,ct));
        });
        api.MapDelete("/engineering/library/{id:guid}",async(Guid id,CodeLibraryService library,CancellationToken ct)=>{await library.DeleteAsync(id,ct);return Results.NoContent();});
        api.MapPost("/engineering/library/{id:guid}/notebook",async(Guid id,NotebookInput input,CodeLibraryService library,ConnectionAppService connections,NotebookService notebooks,CancellationToken ct)=>{
            var snippet=await library.GetAsync(id,ct);var connection=await connections.GetAsync(input.ConnectionId,ct);
            if(!connection.CanRead||string.IsNullOrWhiteSpace(input.ObjectPath))return Results.BadRequest("Select a readable source object.");
            var cell=snippet.Language==CodeLanguage.Sql?new NotebookCell {Kind=NotebookCellKind.Sql,Source=snippet.Code}:new NotebookCell {Kind=NotebookCellKind.Python, Source=$"import {snippet.Name}\ndf.head(20)"};
            var notebook=await notebooks.SaveAsync(new Notebook {Name=$"Try {snippet.Name}",ConnectionId=connection.Id,ObjectPath=input.ObjectPath,SampleRows=1000,
                Cells=[new NotebookCell {Kind=NotebookCellKind.Note,Source=$"Trying {snippet.Name} on {input.ObjectPath}."},cell]},ct);
            return Results.Ok(new {notebook.Id});
        });
        api.MapGet("/engineering/flow",async(FlowViewService view,CancellationToken ct)=>{
            var screen=await view.LoadAsync(ct:ct);
            return Results.Ok(new {screen.Caps,screen.Scope,screen.Prefs,groups=screen.Groups.Select(g=>new {g.Id,g.Name,g.Count,g.Collapsed}),
                nodes=screen.Shown.Nodes.Select(n=>new {n.Id,n.Label,n.Detail,n.Status,role=n.Role.ToString(),kind=n.Kind.ToString(),n.PipelineId,n.ConnectionId,n.ObjectPath,n.LastRunId,n.Rows,n.GroupId,n.GroupName,n.Note}),
                links=screen.Shown.Edges.Select(e=>new {e.From,e.To,e.Kind})});
        });
        api.MapGet("/engineering/flow/detail",async(string node,FlowViewService view,CancellationToken ct)=>{
            var screen=await view.LoadAsync(ct:ct);
            if(!screen.Shown.Nodes.Any(n=>n.Id==node))return Results.NotFound();
            var d=await view.DetailAsync(screen.Shown,node,ct);
            return Results.Ok(new {d.Title,d.Status,d.Facts,d.Columns,d.Operations,inputs=d.Inputs.Select(i=>new {i.Id,i.Label,i.Kind}),
                outputs=d.Outputs.Select(o=>new {o.Id,o.Label,o.Kind}),quality=d.Quality.Select(q=>UiText.Sentence(q.Format,q.Args.ToArray())),
                notes=d.Notes.Select(q=>UiText.Sentence(q.Format,q.Args.ToArray())),explanation=d.Why is null?null:UiText.Sentence(d.Why.Head.Format,d.Why.Head.Args.ToArray())});
        });
        api.MapPost("/engineering/flow/preview",async(string node,FlowViewService view,CancellationToken ct)=>{
            var screen=await view.LoadAsync(ct:ct);var n=screen.Shown.Nodes.FirstOrDefault(n=>n.Id==node);if(n is null)return Results.NotFound();
            var p=await view.PreviewAsync(n,ct);return Results.Ok(new {p.Columns,p.Rows,p.Masked});
        });
        api.MapPost("/engineering/flow/position",async(Position position,FlowViewService view,CancellationToken ct)=>{
            if(!double.IsFinite(position.Dx)||!double.IsFinite(position.Dy))return Results.BadRequest("Invalid canvas coordinates.");
            await view.MoveAsync(position.Id,position.Dx,position.Dy,ct);return Results.NoContent();
        });
        api.MapPost("/engineering/flow/reset",async(FlowViewService view,CancellationToken ct)=>{await view.ResetAsync(ct);return Results.NoContent();});
        api.MapPost("/engineering/flow/collapse",async(Collapse groups,FlowViewService view,CancellationToken ct)=>{await view.SetAllCollapsedAsync(groups.Groups,ct);return Results.NoContent();});
        api.MapPost("/engineering/flow/{id:guid}/rebuild",async(Guid id,PipelineAppService pipelines,FlowGraphService flow,CancellationToken ct)=>{
            await pipelines.GetAsync(id,ct);var result=await flow.RebuildDownstreamAsync(id,ct);return Results.Ok(new {result.Scenario.Id,result.Scenario.Name,result.Steps});
        });
        api.MapPost("/engineering/flow/explain",async(Question input,FlowExplainer explain,CancellationToken ct)=>{
            var points=await explain.AnswerAsync(input.Text,input.Selected,ct);return Results.Ok(new {points=points?.Select(q=>UiText.Sentence(q.Format,q.Args.ToArray()))});
        });
        api.MapPost("/engineering/prepare/{id:guid}/action", async (Guid id, PreparationAction input, PipelineAppService pipelines, CancellationToken ct) =>
        {
            if (!await pipelines.CanEditAsync(id,ct)) return Results.Forbid();
            StepDefinition? step=input.Kind switch {
                "rename" when !string.IsNullOrWhiteSpace(input.Value) => Prepare.Rename(input.Column,input.Value.Trim()),
                "replace" when !string.IsNullOrEmpty(input.Value) => Prepare.FindReplace(input.Column,input.Value,input.Replacement??""),
                "deduplicate" => Prepare.Dedupe(), _ => null
            };
            return step is null ? Results.BadRequest("Choose a valid preparation action.") : Results.Ok(step);
        });
        api.MapPost("/engineering/prepare/{id:guid}",async(Guid id,PrepareRequest request,PipelineAppService pipelines,SensitiveDataService sensitive,CancellationToken ct)=>{
            var d=await pipelines.GetAsync(id,ct);
            if(request.Revision!=d.UpdatedAt)return Results.Conflict("The saved pipeline changed. Reload before preparing data.");
            if(request.Steps.Any(s=>s.Kind is not (StepKind.Clean or StepKind.Convert or StepKind.Deduplicate or StepKind.Derive or StepKind.Filter or StepKind.NullHandling or StepKind.Rename or StepKind.Select or StepKind.Split)))
                return Results.BadRequest("This preparation action is unsupported.");
            d.Steps.AddRange(request.Steps);
            var (p,masked)=await sensitive.ApplyAsync(d,await pipelines.PreviewOutputAsync(d,400,ct),ct);
            var cols=p.Columns.Select((c,i)=>Prepare.Profile(c,p.Rows.Select(r=>r[i]).ToList())).ToList();
            var actions=new List<PrepareAction>();
            if(request.Column is {} index&&index>=0&&index<p.Columns.Count){
                var values=p.Rows.Select(r=>r[index]).ToList();
                actions=masked.Contains(p.Columns[index].Name,StringComparer.OrdinalIgnoreCase)
                    ?Prepare.Suggest(p.Columns[index],[],null,p.Columns).Where(a=>a.Group=="Column").ToList()
                    :Prepare.Suggest(p.Columns[index],values,request.Row is {} row&&row>=0&&row<values.Count?values[row]:null,p.Columns);
            }
            var rowComparer=EqualityComparer<object?[]>.Create((a,b)=>StructuralComparisons.StructuralEqualityComparer.Equals(a,b),
                a=>StructuralComparisons.StructuralEqualityComparer.GetHashCode(a));
            return Results.Ok(new {columns=cols.Select(c=>new {c.Name,type=c.Type.ToString(),c.Rows,c.Empty,c.Distinct,c.LooksLike,top=c.Top.Select(t=>new{t.Value,t.Count})}),
                p.Rows,rejections=p.Rejections.Count,masked,duplicates=p.Rows.Count-p.Rows.Distinct(rowComparer).Count(),actions});
        });
    }
}


