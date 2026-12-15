namespace DataEngineering.Profiling;

/// <summary>Numeric profile contract. The compatibility switch is read once per column and preserves the former accumulator for rollback.</summary>
internal sealed class NumericProfileStatistics
{
    private readonly MathNet.Numerics.Statistics.RunningStatistics? _library;
    private long _count;
    private double _mean;
    private double _m2;

    public NumericProfileStatistics()
    {
        if (!AppContext.TryGetSwitch("Daxora.Profiling.UseLegacyMoments", out var legacy) || !legacy)
            _library = new();
    }

    public long Count => _library?.Count ?? _count;
    public double Mean => _library?.Mean ?? _mean;
    public double SampleDeviation => Count < 2 ? 0 : _library?.StandardDeviation ?? Math.Sqrt(_m2 / (_count - 1));

    public void Add(double value)
    {
        if (_library is not null)
        {
            _library.Push(value);
            return;
        }
        var delta = value - _mean;
        _mean += delta / ++_count;
        _m2 += delta * (value - _mean);
    }
}
