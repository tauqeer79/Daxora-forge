using System.Runtime.CompilerServices;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

/// <summary>Rows kept between the line that produces them and the branches that read them.</summary>
public interface IRowSpool : IAsyncDisposable
{
    long Rows { get; }
    /// <summary>Stores a copy of the row (later steps may change the array in place).</summary>
    ValueTask WriteAsync(object?[] row, CancellationToken ct);
    /// <summary>Ends writing; reading may then start (any number of times).</summary>
    ValueTask CompleteAsync();
    IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct);
}

/// <summary>In-memory spool for previews.</summary>
public sealed class MemorySpool : IRowSpool
{
    private readonly List<object?[]> _rows = [];
    public long Rows => _rows.Count;
    public ValueTask WriteAsync(object?[] row, CancellationToken ct) { _rows.Add((object?[])row.Clone()); return ValueTask.CompletedTask; }
    public ValueTask CompleteAsync() => ValueTask.CompletedTask;
    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var r in _rows) { ct.ThrowIfCancellationRequested(); yield return (object?[])r.Clone(); }
        await Task.CompletedTask;
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// Spool on disk for agent runs: rows are written with a type tag per value, so types come back exactly
/// (decimal stays decimal, dates keep their kind). The file is deleted when the spool is disposed.
/// </summary>
public sealed class FileSpool : IRowSpool
{
    private readonly string _path;
    private FileStream? _stream;
    private BinaryWriter? _writer;
    public long Rows { get; private set; }

    public FileSpool(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, $"spool-{Guid.NewGuid():N}.bin");
        _stream = new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
        _writer = new BinaryWriter(_stream);
    }

    public ValueTask WriteAsync(object?[] row, CancellationToken ct)
    {
        var w = _writer ?? throw new InvalidOperationException("The spool is closed for writing.");
        w.Write(row.Length);
        foreach (var v in row) Put(w, v);
        Rows++;
        return ValueTask.CompletedTask;
    }

    public ValueTask CompleteAsync()
    {
        _writer?.Flush(); _writer?.Dispose(); _writer = null;
        _stream?.Dispose(); _stream = null;
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (_writer is not null) await CompleteAsync();
        await using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var r = new BinaryReader(fs);
        for (long i = 0; i < Rows; i++)
        {
            if ((i & 4095) == 0) ct.ThrowIfCancellationRequested();
            var row = new object?[r.ReadInt32()];
            for (var k = 0; k < row.Length; k++) row[k] = Get(r);
            yield return row;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CompleteAsync();
        try { File.Delete(_path); } catch (IOException) { /* temp file; the run folder is removed anyway */ }
    }

    private static void Put(BinaryWriter w, object? v)
    {
        switch (v)
        {
            case null: w.Write((byte)0); break;
            case string s: w.Write((byte)1); w.Write(s); break;
            case long l: w.Write((byte)2); w.Write(l); break;
            case int i: w.Write((byte)3); w.Write(i); break;
            case decimal m: w.Write((byte)4); w.Write(m); break;
            case double d: w.Write((byte)5); w.Write(d); break;
            case bool b: w.Write((byte)6); w.Write(b); break;
            case DateTime dt: w.Write((byte)7); w.Write(dt.ToBinary()); break;
            case DateTimeOffset o: w.Write((byte)8); w.Write(o.UtcTicks); w.Write((short)o.Offset.TotalMinutes); break;
            case Guid g: w.Write((byte)9); w.Write(g.ToByteArray()); break;
            case byte[] bytes: w.Write((byte)10); w.Write(bytes.Length); w.Write(bytes); break;
            case short sh: w.Write((byte)11); w.Write(sh); break;
            case float f: w.Write((byte)12); w.Write(f); break;
            case DateOnly d0: w.Write((byte)13); w.Write(d0.DayNumber); break;
            case TimeSpan ts: w.Write((byte)14); w.Write(ts.Ticks); break;
            case byte by: w.Write((byte)15); w.Write(by); break;
            default: w.Write((byte)1); w.Write(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""); break;
        }
    }

    private static object? Get(BinaryReader r) => r.ReadByte() switch
    {
        0 => null,
        1 => r.ReadString(),
        2 => r.ReadInt64(),
        3 => r.ReadInt32(),
        4 => r.ReadDecimal(),
        5 => r.ReadDouble(),
        6 => r.ReadBoolean(),
        7 => DateTime.FromBinary(r.ReadInt64()),
        8 => ReadOffset(r),
        9 => new Guid(r.ReadBytes(16)),
        10 => r.ReadBytes(r.ReadInt32()),
        11 => r.ReadInt16(),
        12 => r.ReadSingle(),
        13 => DateOnly.FromDayNumber(r.ReadInt32()),
        14 => new TimeSpan(r.ReadInt64()),
        15 => r.ReadByte(),
        var t => throw new InvalidDataException($"Spool value tag {t} is unknown."),
    };

    private static DateTimeOffset ReadOffset(BinaryReader r)
    {
        var utc = r.ReadInt64(); var off = TimeSpan.FromMinutes(r.ReadInt16());
        return new DateTimeOffset(utc + off.Ticks, off);
    }
}

/// <summary>
/// The steps of one line (main line or branch) as a chain of step engines cut at the tap points: after the first k
/// enabled steps, every row is also written to the spools tapped there. With no taps this is exactly one StepEngine.
/// </summary>
public sealed class StepChain
{
    private readonly List<(StepEngine Engine, int End)> _segments = [];
    private readonly IReadOnlyDictionary<int, List<IRowSpool>> _taps;
    private readonly IReadOnlyList<FlowColumn> _input;

    public StepChain(IReadOnlyList<FlowColumn> input, IReadOnlyList<StepDefinition> steps, IOtherSourceReader others, Expressions.EvalContext ctx,
        IAiEnricher? ai = null, IPythonRunner? python = null, IReadOnlyDictionary<int, List<IRowSpool>>? taps = null)
    {
        _input = input;
        _taps = taps ?? new Dictionary<int, List<IRowSpool>>();
        var enabled = steps.Where(s => s.Enabled).ToList();
        var cuts = _taps.Keys.Where(k => k > 0 && k < enabled.Count).Append(enabled.Count).Distinct().Order().ToList();
        var cols = input;
        var start = 0;
        foreach (var end in cuts)
        {
            if (end <= start) continue;
            var e = new StepEngine(cols, enabled.GetRange(start, end - start), others, ctx, ai, python);
            _segments.Add((e, end));
            cols = e.Output;
            start = end;
        }
        Output = cols;
        StepCount = enabled.Count;
    }

    public IReadOnlyList<FlowColumn> Output { get; }
    public int StepCount { get; }
    public IEnumerable<StepStats> Stats { get { Settle(); return _segments.SelectMany(s => s.Engine.Stats); } }
    public IReadOnlyList<ModelScoreStats> ModelScores => _segments.SelectMany(s => s.Engine.ModelScores).ToList();

    // The streams in pipeline order, each timed inclusively; a stream's own time is its time minus the one before it.
    private readonly List<StepStats> _order = [];
    private readonly StepStats _read = new() { Step = "Read" };
    private readonly List<StepStats> _spools = [];
    private double _spoolSeconds;

    /// <summary>Seconds spent waiting for the source rows handed to Run (reading and mapping them, upstream of every step).</summary>
    public double ReadSeconds { get { Settle(); return _read.Seconds; } }
    /// <summary>Seconds spent copying rows to branch spool files.</summary>
    public double SpoolSeconds { get { Settle(); return _spoolSeconds; } }

    public IAsyncEnumerable<object?[]> Run(IAsyncEnumerable<object?[]> source, Action<RowRejection> reject, CancellationToken ct)
    {
        _order.Clear();
        _spools.Clear();
        _order.Add(_read);
        var stream = Tee(StepEngine.Timed(source, _read, ct), 0, ct);
        foreach (var (engine, end) in _segments)
        {
            stream = Tee(engine.Run(stream, reject, ct), end, ct);
            _order.AddRange(engine.Stats);
        }
        return stream;
    }

    private void Settle()
    {
        long previous = 0;
        foreach (var s in _order)
        {
            s.Seconds = Math.Max(0, s.InclusiveTicks - previous) / (double)System.Diagnostics.Stopwatch.Frequency;
            previous = Math.Max(previous, s.InclusiveTicks);
        }
        _spoolSeconds = _spools.Sum(s => s.Seconds);
    }

    private IAsyncEnumerable<object?[]> Tee(IAsyncEnumerable<object?[]> input, int at, CancellationToken ct)
    {
        if (!_taps.TryGetValue(at, out var spools) || spools.Count == 0) return input;
        var timer = new StepStats { Step = "Copy rows for branches" };
        _spools.Add(timer);
        _order.Add(timer);
        return StepEngine.Timed(TeeTo(input, spools, ct), timer, ct);
    }

    private static async IAsyncEnumerable<object?[]> TeeTo(IAsyncEnumerable<object?[]> input, List<IRowSpool> spools, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var r in input.WithCancellation(ct))
        {
            foreach (var s in spools) await s.WriteAsync(r, ct);
            yield return r;
        }
        foreach (var s in spools) await s.CompleteAsync();
    }
}

/// <summary>Answers Lookup/Union reads of another branch (or the main line) from its spool; everything else goes to the inner reader.</summary>
public sealed class BranchOtherSources(IOtherSourceReader inner) : IOtherSourceReader
{
    private readonly Dictionary<Guid, (IRowSpool Spool, IReadOnlyList<FlowColumn> Columns)> _outputs = [];

    public void Register(Guid branchId, IRowSpool spool, IReadOnlyList<FlowColumn> columns) => _outputs[branchId] = (spool, columns);

    public async IAsyncEnumerable<object?[]> ReadAsync(OtherSource source, IReadOnlyList<ForeignColumn> columns, [EnumeratorCancellation] CancellationToken ct)
    {
        if (source.BranchId is not { } id)
        {
            await foreach (var r in inner.ReadAsync(source, columns, ct)) yield return r;
            yield break;
        }
        if (!_outputs.TryGetValue(id, out var o)) throw new RunFailedException($"Step reads {source.ObjectPath}, whose rows are not available yet.");
        var idx = columns.Select(c => o.Columns.ToList().FindIndex(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
        var missing = columns.Where((c, i) => idx[i] < 0).Select(c => c.Name).ToList();
        if (missing.Count > 0) throw new RunFailedException($"{source.ObjectPath} has no column(s) {string.Join(", ", missing)}.");
        await foreach (var r in o.Spool.ReadAsync(ct))
        {
            var row = new object?[idx.Length];
            for (var i = 0; i < idx.Length; i++) row[i] = r[idx[i]];
            yield return row;
        }
    }
}

/// <summary>Plans which spools a branched run needs: the input of every branch and the output of every line another branch reads.</summary>
public sealed class BranchSpools : IAsyncDisposable
{
    private readonly Func<IRowSpool> _create;
    private readonly Dictionary<(Guid Line, int At), IRowSpool> _taps = [];
    private readonly Dictionary<Guid, IRowSpool> _outputs = [];
    public static readonly Guid Main = PipelineBranch.MainId;

    public BranchSpools(Func<IRowSpool> create) => _create = create;

    /// <summary>The spool fed by <paramref name="line"/> after <paramref name="at"/> enabled steps (created once and shared).</summary>
    public IRowSpool Tap(Guid line, int at)
    {
        if (!_taps.TryGetValue((line, at), out var s)) _taps[(line, at)] = s = _create();
        return s;
    }

    /// <summary>Taps a line must write, grouped by position: inputs of its child branches, and its output when read by a join.</summary>
    public Dictionary<int, List<IRowSpool>> TapsOf(Guid line, int stepCount, IEnumerable<(Guid? From, int SplitAfter)> branches, IEnumerable<Guid> readByJoins)
    {
        var d = new Dictionary<int, List<IRowSpool>>();
        void Add(int at, IRowSpool s) { if (!d.TryGetValue(at, out var l)) d[at] = l = []; if (!l.Contains(s)) l.Add(s); }
        foreach (var (from, at) in branches.Where(b => (b.From ?? Main) == line)) Add(at, Tap(line, at));
        if (readByJoins.Contains(line)) { var o = Tap(line, stepCount); _outputs[line] = o; Add(stepCount, o); }
        return d;
    }

    public IRowSpool? OutputOf(Guid line) => _outputs.GetValueOrDefault(line);

    public async ValueTask DisposeAsync()
    {
        foreach (var s in _taps.Values) await s.DisposeAsync();
    }
}
