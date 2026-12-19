using System.Data.Common;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

internal static partial class WarehousePublicationStore
{
    // Validate the physical results inside the existing activation transaction, with the stage locked.
    // EXCEPT alone cannot detect repeated copies of the same row. Compare group counts too.
    private static async Task ValidateSummaryAsync(DbCommand cmd,PublishedWarehouse publication,
        PublishedWarehouseManifest summary,string stage,bool pg,Func<string,string> q,CancellationToken ct)
    {
        var map=summary.Semantics.Summary!;
        var fact=publication.Tables.SingleOrDefault(t=>t.DestinationTable==map.DetailTable && t.Semantics.Role=="Fact"
            && t.SourceObject==summary.SourceObject && t.Semantics.Summary==null)
            ??throw new InvalidOperationException("Summary detail lineage is missing.");
        string Table(string name)=>q(stage)+"."+q(name);
        var keys=new List<string>();
        var expected=new List<string>();
        var actual=new List<string>();
        if(map.Version!=1 || summary.Semantics.Role!="Aggregate" || map.Measures.Count==0)
            throw new InvalidOperationException("Unsupported summary contract.");
        foreach(var dimension in map.Dimensions)
        {
            var expr=q(dimension);
            if(dimension==map.PeriodColumn)
            {
                if(map.DetailDate==null || map.TimeLevel is not ("day" or "week" or "month" or "quarter" or "year"))
                    throw new InvalidOperationException("Invalid summary calendar.");
                var d=q(map.DetailDate);
                expr=pg?$"date_trunc('{map.TimeLevel}',{d})::date":map.TimeLevel switch {
                    "day"=>$"CAST({d} AS date)",
                    "week"=>$"DATEADD(day,-((DATEDIFF(day,CONVERT(date,'19000101',112),{d})%7+7)%7),CAST({d} AS date))",
                    "month"=>$"DATEFROMPARTS(YEAR({d}),MONTH({d}),1)",
                    "quarter"=>$"DATEFROMPARTS(YEAR({d}),(DATEPART(quarter,{d})-1)*3+1,1)",
                    _=>$"DATEFROMPARTS(YEAR({d}),1,1)" };
            }
            keys.Add(expr);actual.Add(q(dimension));
        }
        expected.AddRange(keys);
        string count=pg?"COUNT":"COUNT_BIG";
        foreach(var m in map.Measures)
        {
            var input=m.DetailColumn==null?"*":q(m.DetailColumn);
            if(m.Calculation is {} formula)
            {
                if(!pg || formula.Output!=m.Output || formula.Kind.ToString()!=m.Function)
                    throw new InvalidOperationException("Invalid calculated measure metadata.");
                expected.Add(formula.PostgreSql(q));actual.Add(q(m.Output));continue;
            }
            if(m.Function=="Avg")
            {
                if(m.Numerator==null || m.Denominator==null)throw new InvalidOperationException("Missing average components.");
                expected.Add($"SUM({input})");expected.Add($"{count}({input})");
                actual.Add(q(m.Numerator));actual.Add(q(m.Denominator));
                continue;
            }
            expected.Add(m.Function switch {
                "Sum"=>$"SUM({input})","Min"=>$"MIN({input})","Max"=>$"MAX({input})",
                "Count"=>$"{count}({input})","CountDistinct"=>$"{count}(DISTINCT {input})",
                _=>throw new InvalidOperationException("Invalid measure function.")});
            actual.Add(q(m.Output));
        }
        var projection=string.Join(",",Enumerable.Range(0,actual.Count).Select(i=>"v"+i));
        var group=keys.Count==0?"":" GROUP BY "+string.Join(",",keys);
        cmd.CommandText=$"""
            WITH expected({projection}) AS
              (SELECT {string.Join(",",expected)} FROM {Table(map.DetailTable)}{group}),
            observed({projection}) AS
              (SELECT {string.Join(",",actual)} FROM {Table(summary.DestinationTable)})
            SELECT CASE WHEN (SELECT {count}(*) FROM expected)<>(SELECT {count}(*) FROM observed)
              OR EXISTS(SELECT * FROM expected EXCEPT SELECT * FROM observed)
              OR EXISTS(SELECT * FROM observed EXCEPT SELECT * FROM expected) THEN 1 ELSE 0 END
            """;
        if(Convert.ToInt32(await cmd.ExecuteScalarAsync(ct))!=0)
            throw new InvalidOperationException($"Summary {summary.DestinationTable} does not reconcile to {map.DetailTable}. The current warehouse remains active.");
    }
}
