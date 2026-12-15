using DataEngineering.Application;
using DataEngineering.Intelligence;

namespace DataEngineering.Web.Auth;

internal static class DataIqScreenEndpoints
{
    internal sealed record Dataset(Guid ConnectionId, string Path);
    internal sealed record Series(Guid ConnectionId, string Path, string DateColumn, string? Measure, Agg Agg, TimeGrain Grain);
    internal sealed record Sample(Guid ConnectionId, string Path, SampleSpec Spec);
    internal sealed record Scan(Guid ConnectionId, string Path, string? DateColumn, TimeGrain Grain, double Threshold, bool Explain=false);
    internal sealed record RowScan(Guid ConnectionId, string Path, List<string> Columns, double Threshold, int Seed);
    internal sealed record Segment(Guid ConnectionId, string Path, List<string> Columns, int? K, int Seed, string Algorithm, bool Explain=false);

    internal static void MapDataIqScreens(this RouteGroupBuilder api)
    {
        var iq=api.MapGroup("/analytics/iq");
        iq.MapGet("/datasets",async(DataIqService service,CancellationToken ct)=>
            new {datasets=await service.DatasetsAsync(ct),sources=(await service.SourceConnectionsAsync(ct)).Select(c=>new {c.Id,c.Name}),
                methods=Enum.GetNames<SampleMethod>(),grains=Enum.GetNames<TimeGrain>(),aggregations=Enum.GetNames<Agg>(),
                algorithms=new[]{SegmentAlgorithms.KMeans,SegmentAlgorithms.Hierarchical,SegmentAlgorithms.Density}});
        iq.MapGet("/objects/{id:guid}",(Guid id,DataIqService service,CancellationToken ct)=>service.ObjectsAsync(id,ct));
        iq.MapPost("/explore",async(Dataset input,DataIqService service,CancellationToken ct)=>
            Summary(await service.ExploreAsync(input.ConnectionId,input.Path,ct)));
        iq.MapPost("/explain",async(Dataset input,DataIqService service,CancellationToken ct)=>
        {
            var d=await service.ExploreAsync(input.ConnectionId,input.Path,ct);
            return await service.ExplainAsync($"Profile of {input.Path}",new {d.Rows,d.SourceRows,d.Sampled,
                columns=d.Columns.Select(c=>new {c.Name,kind=c.Kind.ToString(),c.Missing,c.Distinct,mean=Finite(c.Mean),median=Finite(c.Median),min=Finite(c.Min),max=Finite(c.Max),c.Outliers}),
                correlations=Pairs(d).Where(p=>Math.Abs(p.Value)>=.5)},ct);
        });
        iq.MapPost("/series",async(Series input,DataIqService service,CancellationToken ct)=>
        {
            var s=await service.SeriesAsync(input.ConnectionId,input.Path,input.DateColumn,input.Measure,input.Agg,input.Grain,ct);
            return new {s.Points,trend=new{s.Trend.Direction,slope=Finite(s.Trend.SlopePerPeriod),r2=Finite(s.Trend.R2),changePct=Finite(s.Trend.ChangePct)}};
        });
        iq.MapPost("/sample",(Sample input,DataIqService service,CancellationToken ct)=>service.SampleAsync(input.ConnectionId,input.Path,input.Spec,ct));
        iq.MapPost("/anomalies",async(Scan input,DataIqService service,CancellationToken ct)=>
        {
            var scan=await service.AnomaliesAsync(input.ConnectionId,input.Path,new(input.DateColumn,input.Grain,input.Threshold),ct);
            var rows=scan.Select(a=>new {kind=a.Kind.ToString(),a.Column,a.Where,value=Finite(a.Value),expected=Finite(a.Expected),score=Finite(a.Score),a.Explanation}).ToList();
            var explanation=input.Explain ? await service.ExplainAsync($"Anomalies in {input.Path}", rows.OrderByDescending(a=>Math.Abs(a.score??0)).Take(25),ct) : null;
            return new {rows,explanation};
        });
        iq.MapPost("/row-anomalies",(RowScan input,DataIqService service,CancellationToken ct)=>
            service.RowAnomaliesAsync(input.ConnectionId,input.Path,input.Columns,new(Threshold:input.Threshold,Seed:input.Seed),ct));
        iq.MapPost("/segments",async(Segment input,DataIqService service,CancellationToken ct)=>
        {
            var r=await service.SegmentAsync(input.ConnectionId,input.Path,input.Columns,input.K,input.Seed,ct,input.Algorithm);
            var profiles=r.Profiles.Select(p=>new {p.Segment,p.Size,p.Share,distinctive=p.Distinctive.Select(v=>new {v.Feature,mean=Finite(v.Mean),overall=Finite(v.Overall),lift=Finite(v.Lift)})}).ToList();
            var silhouette=Finite(r.Silhouette);
            var explanation=input.Explain?await service.ExplainAsync($"Segments of {input.Path}",new {r.K,silhouette,profiles},ct):null;
            return new {r.K,silhouette,r.Algorithm,r.Noise,r.Settings,profiles,tried=r.Tried.Select(t=>new {t.K,score=Finite(t.Silhouette)}),explanation};
        });
    }
    private sealed record Pair(string Left,string Right,double Value);
    private static IEnumerable<Pair> Pairs(ExploreView d)
    {
        for(int i=0;i<d.CorrelationNames.Count;i++)
            for(int j=i+1;j<d.CorrelationNames.Count;j++)
                if(double.IsFinite(d.Correlation[i,j]))yield return new(d.CorrelationNames[i],d.CorrelationNames[j],d.Correlation[i,j]);
    }
    private static double? Finite(double? x)=>x is double n && double.IsFinite(n)?n:null;
    private static object Summary(ExploreView d)=>new {d.Dataset,d.Rows,d.SourceRows,d.Sampled,d.Histograms,
        columns=d.Columns.Select(c=>new {c.Name,kind=c.Kind.ToString(),c.Count,c.Missing,c.MissingPct,c.Unparsed,c.Distinct,
            mean=Finite(c.Mean),std=Finite(c.Std),min=Finite(c.Min),q1=Finite(c.Q1),median=Finite(c.Median),q3=Finite(c.Q3),max=Finite(c.Max),skew=Finite(c.Skew),c.Outliers,c.First,c.Last,
            top=c.Top.Select(v=>new{v.Value,v.Count})}),d.CorrelationNames,
        correlation=Enumerable.Range(0,d.CorrelationNames.Count).Select(i=>Enumerable.Range(0,d.CorrelationNames.Count).Select(j=>Finite(d.Correlation[i,j])))};
}
