namespace DataEngineering.Domain;

// Source names on approval, mapped physical columns on the executable step.
// Never accept SQL from a model or browser. Derived results are exact-grain only.
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<CalculationKind>))]
public enum CalculationKind { Ratio, Percentage, WeightedMean, WeightedPercentage, Opening, Closing, ExactDistinct }
public sealed record MeasureFormula(string Output, CalculationKind Kind, string Value, string? By=null)
{
    public bool Snapshot => Kind is CalculationKind.Opening or CalculationKind.Closing;
    public bool Distinct => Kind==CalculationKind.ExactDistinct;
    public void Validate(Func<string,CanonicalType> type)
    {
        static bool Numeric(CanonicalType t)=>t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal;
        if(!Enum.IsDefined(Kind) || string.IsNullOrWhiteSpace(Output) ||
           !System.Text.RegularExpressions.Regex.IsMatch(Output,@"\A[A-Za-z_][A-Za-z0-9_]{0,62}\z") ||
           string.IsNullOrWhiteSpace(Value) || (!Distinct && !Numeric(type(Value))) ||
           (Distinct ? By!=null : string.IsNullOrWhiteSpace(By) ||
              (Snapshot ? type(By) is not (CanonicalType.Date or CanonicalType.DateTime) : !Numeric(type(By)))))
            throw new InvalidOperationException("Review the measure name, input types and weighting or date field.");
    }

    // Both callers supply their provider's identifier quoting function.
    public string PostgreSql(Func<string,string> quote)
    {
        var value=quote(Value);
        if(Distinct)return $"COUNT(DISTINCT {value})";
        var by=quote(By!);
        if(Snapshot)
        {
            var order=Kind==CalculationKind.Opening?"ASC":"DESC";
            // Fail closed for missing or tied timestamps within a series.
            return $"(array_agg({value} ORDER BY {by} {order}))[1]::numeric / CASE WHEN count(*)=count(DISTINCT {by}) AND count(*)=count({value}) THEN 1 ELSE 0 END";
        }
        var weighted=Kind is CalculationKind.WeightedMean or CalculationKind.WeightedPercentage;
        var numerator=weighted?$"{value}::numeric * {by}::numeric":$"{value}::numeric";
        var factor=Kind==CalculationKind.Percentage?"100":"1";
        // Weighted percentages retain their input scale. Null pairs contribute to neither component.
        var pair=$"FILTER (WHERE {value} IS NOT NULL AND {by} IS NOT NULL)";
        return $"round(({factor} * sum({numerator}) {pair}) / NULLIF(sum({by}::numeric) {pair},0),10)";
    }
}
