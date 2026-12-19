using DataEngineering.Domain;
using System.Globalization;

namespace DataEngineering.Application.Modeling;

public sealed record SummaryOption(string Level,long? Groups,long? Bytes,double? Reduction,string Evidence,bool Recommended);
public sealed record SummaryAdvice(Guid EntityId,string Source,string Name,long Rows,bool Complete,string? Date,
    string[] Available,string[] Dimensions,string[] Required,string[] Excluded,SummaryOption[] Options,string[] Levels,string Reason)
{
    public string? PreferredLevel {get;init;}
    public long EstimatedDetailBytes {get;init;}
    public string[] SumInputs {get;init;}=[];
    public MeasureFormula[] SuggestedMeasures {get;init;}=[];
    public MeasureFormula[] Formulas {get;init;}=[];
    public string[] NumericInputs {get;init;}=[];
    public string[] DistinctInputs {get;init;}=[];
}

/// <summary>Plans only. Uses the existing profiled columns, ordered pair sets and pipeline mappings.</summary>
public static class SummaryAdvisor
{
    // Policy estimates bytes avoided between refreshes, not observed query counts.
    // Reserve one detail read for refresh plus the estimated summary write.
    public static bool WorthMaterializing(string usage,long rows,long detailBytes,SummaryOption option)
    {
        if(usage=="Detail" || option.Groups is not long groups || groups<=0 || groups>=rows ||
           option.Bytes is not long bytes || bytes<=0 || detailBytes<=0 ||
           option.Reduction is not double reduction || reduction<(usage=="Import"?90:60)) return false;
        int scans=usage switch {"Live"=>12,"Import"=>2,_=>4};
        decimal net=scans*((decimal)detailBytes-bytes)-detailBytes-bytes;
        return net>=8192; // at least one database page of net savings
    }
    public static readonly string[] Usages=["Live","Import","Detail","Both","SummaryOnly","Custom"];
    public static readonly string[] Calendar=["day","week","month","quarter","year"];
    public static string[] Rollups(string level)=>level switch {
        "day"=>Calendar, "month"=>["month","quarter","year"], "quarter"=>["quarter","year"], _=>[level] };

    // The detail pipeline has already typed, cleansed and checked each value. Reuse its
    // committed private stage through the existing provider planner and dependency graph.
    public static void TryStagePushdown(PipelineDefinition detail,PipelineDefinition summary)
    {
        var original=summary.Source;
        var mappings=summary.Columns;
        var rules=summary.QualityRules;
        var mapped=detail.Columns.Where(c=>c.Include).ToList();
        if(mapped.Any(c=>c.TargetType.Type is CanonicalType.DateTimeOffset or CanonicalType.Double))return;
        summary.Source=new(){ConnectionId=detail.Target.ConnectionId,ObjectPath=detail.Target.Schema+"."+detail.Target.Table};
        summary.Columns=mapped.Select(c=>new ColumnMapping {
            SourceName=c.TargetName,TargetName=c.TargetName,SourceType=c.TargetType.ToString(),
            SourceCanonical=c.TargetType.Type,SourceLength=c.TargetType.Length,SourceNullable=c.Nullable,
            TargetType=new ColumnType(c.TargetType.Type,c.TargetType.Length,c.TargetType.Precision,c.TargetType.Scale),
            Nullable=c.Nullable,Trim=false,OnError=OnConversionError.FailRun
        }).ToList();
        // All detail quality rules still execute once on the source. The aggregate is also
        // independently recomputed and checked under the publication lock.
        summary.QualityRules=[];
        if(!DataEngineering.Compiler.PipelineCompiler.InDatabase(summary,"postgresql","postgresql").Ok)
        {
            // The ordinary engine can consume the same validated stage when
            // native compilation declines a function (for example AVG). Reference
            // checks belong on detail rows, before group keys disappear.
            if(summary.WarehouseSemantics?.Summary is {} map &&
                detail.Target.Schema.StartsWith("dx_stage_",StringComparison.Ordinal) &&
                rules.Count>0 && rules.All(r=>r.Kind==QualityRuleKind.ReferenceExists) &&
                !summary.Steps.SelectMany(s=>s.Aggregates).Any(a=>a.Function==AggregateFunction.Calculated))
            {
                summary.WarehouseSemantics=summary.WarehouseSemantics with {Summary=map with {
                    DetailSource=original.ObjectPath,Execution="Staged detail pipeline"}};
                return;
            }
            summary.Source=original;summary.Columns=mappings;summary.QualityRules=rules;
            return;
        }
        summary.RunInDatabase=true;
        var semantics=summary.WarehouseSemantics!;
        summary.WarehouseSemantics=semantics with {Summary=semantics.Summary! with
            { DetailSource=original.ObjectPath,Execution="PostgreSQL staged INSERT SELECT" }};
    }

    // Opt in only after the job owner, destination, model revision and previous publication
    // have been verified. Otherwise the existing full grouped refresh remains authoritative.
    public static void BindSnapshot(PipelineDefinition pipeline, PublishedWarehouse previous)
    {
        if(!pipeline.RunInDatabase || pipeline.WarehouseSemantics is not { Summary: {} next } semantics ||
           semantics.ModelId!=previous.ModelId || next.Execution!="PostgreSQL staged INSERT SELECT" ||
           next.Dimensions.Count==0 || pipeline.Target.Schema is not { } stage ||
           !stage.StartsWith("dx_stage_",StringComparison.Ordinal) ||
           pipeline.Source.ObjectPath!=stage+"."+next.DetailTable ||
           pipeline.Source.ConnectionId!=pipeline.Target.ConnectionId) return;
        var snapshot=previous.SharedSnapshotSchema??previous.ReleaseSchema;
        if(snapshot==null || !snapshot.StartsWith("dx_release_",StringComparison.Ordinal) ||
           !Guid.TryParseExact(snapshot[11..],"N",out var release) || release==Guid.Empty) return;
        var prior=previous.Tables.SingleOrDefault(t=>t.DestinationTable==pipeline.Target.Table)?.Semantics.Summary;
        var detail=previous.Tables.SingleOrDefault(t=>t.DestinationTable==next.DetailTable);
        if(prior==null || detail==null || prior.Version!=next.Version || prior.DetailTable!=next.DetailTable ||
           prior.DetailGrain!=next.DetailGrain || prior.DetailDate!=next.DetailDate ||
           prior.PeriodColumn!=next.PeriodColumn || prior.TimeLevel!=next.TimeLevel ||
           !prior.Dimensions.SequenceEqual(next.Dimensions) || !prior.Measures.SequenceEqual(next.Measures) ||
           !pipeline.Columns.Where(c=>c.Include).Select(c=>c.SourceName).SequenceEqual(detail.OutputColumns.Select(c=>c.Name)))
            return;
        pipeline.WarehouseSemantics=semantics with {Summary=next with {
            PriorSnapshot=release,Execution="PostgreSQL affected groups (full detail comparison)" }};
    }

    public static SummaryAdvice Plan(ModelEntity entity,ObjectProfile? profile,AnalyticalPreferences? preferences)
    {
        var rows=profile?.RowsScanned??0;
        var full=profile?.IsComplete==true;
        var usage=preferences?.Usage??"Both";
        var saved=preferences?.Selections.SingleOrDefault(x=>x.EntityId==entity.Id);
        var included=entity.Columns.Where(x=>x.Include).ToArray();
        var p=profile?.Columns.ToDictionary(x=>x.Name,StringComparer.Ordinal)??[];
        var date=included.FirstOrDefault(x=>x.Semantic==ColumnSemantic.Date && p.TryGetValue(x.SourceName,out var cp) &&
            cp.Type.Type is CanonicalType.Date or CanonicalType.DateTime)?.SourceName;
        var required=entity.Columns.Where(x=>x.MeasurementContext!=null).Select(x=>x.SourceName).Distinct().ToArray();
        var available=included.Where(x=>x.Semantic is ColumnSemantic.ForeignKey or ColumnSemantic.Attribute or ColumnSemantic.Code or ColumnSemantic.Flag)
            .Select(x=>x.SourceName).Where(x=>!required.Contains(x) && p.TryGetValue(x,out var c) && !c.Unique && !c.DistinctCapped &&
                !c.Is(ColumnFlags.Sensitive) && c.Distinct>1 && c.Distinct<=Math.Min(1000,rows/3) && c.MaxLength is not >100)
            .OrderBy(x=>p[x].Distinct).ThenBy(x=>x,StringComparer.Ordinal).ToArray();
        var dims=saved?.Dimensions??available.Take(1).ToArray();
        if(dims.Any(x=>!available.Contains(x)) || dims.Distinct().Count()!=dims.Length)
            throw new ValidationException("The selected summary dimensions are no longer available. Review your choices.");
        var keys=dims.Concat(required).Distinct().ToArray();
        long? joint=null;
        if(full && keys.Length==0)joint=1;
        if(full && keys.Length==1 && p.TryGetValue(keys[0],out var k) && !k.DistinctCapped)joint=k.Distinct+(k.Nulls>0?1:0);
        if(full && keys.Length==2 && profile!.PairSignatures.FirstOrDefault(s=>s.NonNullRows==rows &&
            ((s.First==keys[0] && s.Second==keys[1]) || (s.First==keys[1] && s.Second==keys[0]))) is {} pair)
            joint=pair.Forward.Distinct().LongCount();
        // An upper bound is safe for recommending reduction even if dimensions correlate.
        var bounded=false;
        if(full && joint==null && keys.Length>0 && keys.All(x=>p.TryGetValue(x,out var field) &&
            !field.DistinctCapped && field.NonNull+field.Nulls==rows && (field.Distinct>0 || field.Nulls==rows)))
        {
            joint=1;
            foreach(var key in keys)
                joint=(long)Math.Min(rows,(decimal)joint.Value*(p[key].Distinct+(p[key].Nulls>0?1:0)));
            bounded=true;
        }
        SummaryOption Option(string level)
        {
            long? groups=joint;
            var proof=bounded?"Upper bound from complete marginal counts":keys.Length==2?"Observed joint hashes":"Profiled distinct groups";
            if(level!="all")
            {
                groups=null;
                var c=p[date!];
                if(joint.HasValue && DateTime.TryParse(c.Min,CultureInfo.InvariantCulture,DateTimeStyles.None,out var a) &&
                    DateTime.TryParse(c.Max,CultureInfo.InvariantCulture,DateTimeStyles.None,out var b) && b>=a)
                {
                    int Period(DateTime v)=>level switch {
                        "day"=>(int)(v.Date.Ticks/TimeSpan.TicksPerDay),
                        "week"=>(int)(v.Date.Ticks/TimeSpan.TicksPerDay/7),
                        "month"=>v.Year*12+v.Month-1, "quarter"=>v.Year*4+(v.Month-1)/3,_=>v.Year };
                    groups=(long)Math.Min(rows,(decimal)joint.Value*(Period(b)-Period(a)+1+(c.Nulls>0?1:0)));
                    proof=bounded?"Upper bound from date span and marginal counts":"Upper bound from date span and profiled groups";
                }
            }
            if(groups==null)proof="Insufficient full-profile evidence";
            double? reduction=rows>0 && groups.HasValue?Math.Round(100d*(rows-groups.Value)/rows,2):null;
            long? bytes=groups is long size?(long)Math.Min(long.MaxValue,
                (decimal)size*(32L+24L*keys.Length+16L*included.Count(x=>x.Semantic==ColumnSemantic.Measure))):null;
            return new(level,groups,bytes,reduction,proof,false);
        }
        var options=(date==null?new[]{"all"}:Calendar).Select(Option).ToArray();
        // Use narrow projected reads rather than counting large unused descriptions.
        var width=16L+8L*keys.Length+(date==null?0:8)+
            16L*included.Count(c=>c.Semantic==ColumnSemantic.Measure && c.Aggregation!=AggregationKind.None);
        var detailBytes=(long)Math.Min(long.MaxValue,(decimal)rows*width);
        var selected=usage=="Detail"?null:options.Where(x=>full &&
            !string.IsNullOrWhiteSpace(entity.Grain) && WorthMaterializing(usage,rows,detailBytes,x))
            .OrderBy(x=>x.Level==(usage=="Live"?"day":"month")?0:1).FirstOrDefault();
        string[] levels=usage=="Detail"?[]:saved?.Levels??(selected==null?[]:[selected.Level]);
        options=options.Select(o=>o with {Recommended=levels.Contains(o.Level)}).ToArray();
        if(levels.Distinct().Count()!=levels.Length || levels.Any(l=>!options.Any(x=>x.Level==l)))
            throw new ValidationException("Choose valid, distinct summary periods.");
        var advice=new SummaryAdvice(entity.Id,entity.ObjectPath,entity.FriendlyName,rows,full,date,available,dims,required,
            included.Select(x=>x.SourceName).Except(keys).Where(x=>x!=date).ToArray(),options,levels,
            usage=="Detail"?"Keep detail only.":selected==null?"Keep detail unless a useful reduction can be verified.":"Keep detail for drill-through. Each summary adds one grouped refresh.")
        {
            SumInputs=included.Where(c=>c.Semantic==ColumnSemantic.Measure && c.Aggregation==AggregationKind.Sum)
                .Select(c=>c.SourceName).Except(keys).ToArray(),
            PreferredLevel=selected?.Level,EstimatedDetailBytes=detailBytes,
            Formulas=saved?.Formulas??[],
            NumericInputs=included.Where(c=>c.Semantic is not (ColumnSemantic.Identifier or ColumnSemantic.ForeignKey) &&
                p.TryGetValue(c.SourceName,out var input) && input.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal)
                .Select(c=>c.SourceName).ToArray(),
            DistinctInputs=included.Where(c=>c.Semantic is ColumnSemantic.Identifier or ColumnSemantic.ForeignKey or ColumnSemantic.Code)
                .Select(c=>c.SourceName).ToArray()
        };
        return advice with {SuggestedMeasures=entity.SuggestedMeasures.Where(f=>
            (f.Distinct?advice.DistinctInputs:advice.NumericInputs).Contains(f.Value) &&
            (f.Distinct || (f.Snapshot?f.By==advice.Date:advice.NumericInputs.Contains(f.By))) &&
            !advice.Formulas.Any(saved=>saved.Output.Equals(f.Output,StringComparison.OrdinalIgnoreCase) ||
                saved.Kind==f.Kind && saved.Value==f.Value && saved.By==f.By)).ToArray()};
    }
}
