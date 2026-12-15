using System.Globalization;
using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Transformations;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.DataQuality;

/// <summary>
/// Evaluates quality rules over the rows a pipeline writes, in one streaming pass with bounded memory
/// (Unique keeps a hash set, capped). Rules are checked when the design is saved, so evaluation never
/// meets an unknown column or a bad pattern. Expression rules pass only when the expression is TRUE.
/// </summary>
/// <summary>Evidence the runtime gathers before rows flow: previous row count, reference key sets, SQL check values.</summary>
public sealed class QualityInputs
{
    public long? PreviousRows { get; init; }
    /// <summary>Rule id → distinct reference values (as invariant text).</summary>
    public Dictionary<string, HashSet<string>> References { get; init; } = [];
    /// <summary>Rule id → the number the SQL check returned, or the error that stopped it.</summary>
    public Dictionary<string, (decimal? Value, string? Error)> SqlResults { get; } = [];
    public static readonly QualityInputs None = new();
}

public sealed class QualityEvaluator
{
    public const int MaxReferenceKeys = 5_000_000;
    public const int MaxUniqueKeys = 5_000_000;
    public const int MaxSamples = 5;

    private readonly List<Check> _checks = [];
    private readonly DateTime _now;
    private long _rows;

    private readonly QualityInputs _inputs;

    public QualityEvaluator(IReadOnlyList<QualityRule> rules, IReadOnlyList<FlowColumn> output, DateTime nowUtc, QualityInputs? inputs = null)
    {
        _now = nowUtc;
        _inputs = inputs ?? QualityInputs.None;
        var errors = Validate(rules, output);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));
        foreach (var r in rules.Where(r => r.Enabled)) _checks.Add(new Check(r, output, _inputs));
    }

    /// <summary>Whole-load rules that do not look at rows.</summary>
    public static bool IsLoadLevel(QualityRuleKind k) => k is QualityRuleKind.RowCount or QualityRuleKind.Freshness or QualityRuleKind.RowCountVariance or QualityRuleKind.SqlCheck;

    public bool HasRules => _checks.Count > 0;

    /// <summary>Problems that would stop the rules from running; empty means valid for this output schema.</summary>
    public static List<string> Validate(IReadOnlyList<QualityRule> rules, IReadOnlyList<FlowColumn> output)
    {
        var errors = new List<string>();
        var names = output.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules.Where(r => r.Enabled))
        {
            var label = $"Quality rule '{(r.Name.Length > 0 ? r.Name : r.Describe())}'";
            var needsColumn = r.Kind is not (QualityRuleKind.Expression or QualityRuleKind.RowCount or QualityRuleKind.RowCountVariance or QualityRuleKind.SqlCheck);
            if (needsColumn && r.Columns.Count == 0) { errors.Add($"{label}: choose a column."); continue; }
            foreach (var c in r.Columns.Where(c => !names.Contains(c))) errors.Add($"{label}: column '{c}' is not in the output.");
            if (r.TolerancePercent is < 0 or > 100) errors.Add($"{label}: tolerance must be between 0 and 100%.");
            if (r.Severity is QualitySeverity.Reject or QualitySeverity.Quarantine && IsLoadLevel(r.Kind))
                errors.Add($"{label}: {r.Kind} checks the whole load, so it can warn or fail but not reject or quarantine rows.");
            var col = output.FirstOrDefault(c => r.Columns.Count > 0 && string.Equals(c.Name, r.Columns[0], StringComparison.OrdinalIgnoreCase));
            switch (r.Kind)
            {
                case QualityRuleKind.Range:
                    if (string.IsNullOrWhiteSpace(r.Min) && string.IsNullOrWhiteSpace(r.Max)) errors.Add($"{label}: give a minimum, a maximum or both.");
                    else if (col is not null)
                        foreach (var b in new[] { r.Min, r.Max }.Where(b => !string.IsNullOrWhiteSpace(b)))
                            if (Bound.Parse(b!, col.Type.Type) is null) errors.Add($"{label}: '{b}' is not a valid {col.Type.Type} value.");
                    break;
                case QualityRuleKind.Pattern:
                    try { _ = new Regex(r.Pattern ?? "", RegexOptions.None, TimeSpan.FromMilliseconds(100)); if (string.IsNullOrEmpty(r.Pattern)) errors.Add($"{label}: enter a pattern."); }
                    catch (ArgumentException ex) { errors.Add($"{label}: invalid pattern: {ex.Message}"); }
                    break;
                case QualityRuleKind.AllowedValues:
                    if (r.Values.Count == 0) errors.Add($"{label}: list the allowed values.");
                    break;
                case QualityRuleKind.Expression:
                    try
                    {
                        var e = Expression.Compile(r.Expression ?? "", output.Select(c => new ExprColumn(c.Name, c.Type)).ToList());
                        if (e.Type is not (ExprType.Bool or ExprType.Null)) errors.Add($"{label}: the expression must be true or false, not {e.Type}.");
                    }
                    catch (ExpressionException ex) { errors.Add($"{label}: {ex.Message}"); }
                    break;
                case QualityRuleKind.RowCount:
                    if (!long.TryParse(r.Min ?? "0", out var lo) || (!string.IsNullOrWhiteSpace(r.Max) && !long.TryParse(r.Max, out _)) || lo < 0)
                        errors.Add($"{label}: row-count bounds must be whole numbers.");
                    break;
                case QualityRuleKind.DataType:
                    if (r.ExpectedType is null) errors.Add($"{label}: choose the type the values must convert to.");
                    break;
                case QualityRuleKind.ReferenceExists:
                    if (r.Reference is null || r.Reference.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(r.Reference.ObjectPath))
                        errors.Add($"{label}: choose the reference connection and object.");
                    else if (r.ReferencedKey().Count != r.Columns.Count || r.ReferencedKey().Any(string.IsNullOrWhiteSpace)) errors.Add($"{label}: pair every source column with one reference column.");
                    break;
                case QualityRuleKind.RowCountVariance:
                    if (r.TolerancePercent is not > 0) errors.Add($"{label}: give the allowed change in percent (for example 20).");
                    break;
                case QualityRuleKind.SqlCheck:
                    if (r.Reference is null || r.Reference.ConnectionId == Guid.Empty) errors.Add($"{label}: choose the connection the query runs on.");
                    try { QueryGuard.Validate(r.Query); } catch (Exception ex) { errors.Add($"{label}: {ex.Message}"); }
                    if (string.IsNullOrWhiteSpace(r.Min) && string.IsNullOrWhiteSpace(r.Max)) errors.Add($"{label}: give the expected minimum, maximum or both.");
                    foreach (var b in new[] { r.Min, r.Max }.Where(b => !string.IsNullOrWhiteSpace(b)))
                        if (!decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) errors.Add($"{label}: '{b}' is not a number.");
                    break;
                case QualityRuleKind.Freshness:
                    if (r.MaxAgeHours is not > 0) errors.Add($"{label}: give the maximum age in hours.");
                    if (col is not null && col.Type.Type is not (CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset))
                        errors.Add($"{label}: '{col.Name}' is not a date or date-time column.");
                    break;
            }
        }
        return errors;
    }

    /// <summary>True when some rule can remove rows (Reject or Quarantine).</summary>
    public bool FiltersRows => _checks.Any(c => c.Removes);

    /// <summary>
    /// Records the row against every rule. Returns null when the row is kept, otherwise the rule that removes it
    /// and whether it goes to quarantine (Quarantine wins over Reject when both apply).
    /// </summary>
    public (string Rule, bool Quarantine)? Observe(object?[] row)
    {
        _rows++;
        (string, bool)? verdict = null;
        foreach (var c in _checks)
            if (!c.Observe(row, _now) && c.Removes && (verdict is null || (c.Quarantines && !verdict.Value.Item2)))
                verdict = (c.Name, c.Quarantines);
        return verdict;
    }

    public IReadOnlyList<QualityResult> Finish() => _checks.Select(c => c.Result(_rows, _now)).ToList();

    /// <summary>Percentage of rules that passed; null without rules.</summary>
    public static double? Score(IReadOnlyList<QualityResult> results) =>
        results.Count == 0 ? null : Math.Round(100.0 * results.Count(r => r.Passed) / results.Count, 1);

    // ------------------------------------------------------------------ per rule

    private sealed class Check
    {
        private readonly QualityRule _r;
        private readonly int[] _ix;
        private readonly ColumnType _type;
        private readonly object? _min, _max;
        private readonly Regex? _regex;
        private readonly HashSet<string>? _allowed;
        private readonly CompiledExpression? _expr;
        private readonly HashSet<string>? _seen;
        private bool _uniqueCapped;
        private long _checked, _failed;
        private object? _newest;
        private readonly List<string> _samples = [];
        private static readonly EvalContext Ctx = new();
        private readonly int[] _exprIx = [];
        private readonly string[] _names;

        private readonly QualityInputs _in;
        private readonly HashSet<string>? _reference;

        public Check(QualityRule r, IReadOnlyList<FlowColumn> output, QualityInputs inputs)
        {
            _r = r;
            _in = inputs;
            if (r.Kind == QualityRuleKind.ReferenceExists) _reference = inputs.References.GetValueOrDefault(r.Id);
            _ix = r.Columns.Select(c => output.ToList().FindIndex(o => string.Equals(o.Name, c, StringComparison.OrdinalIgnoreCase))).ToArray();
            _type = _ix.Length > 0 ? output[_ix[0]].Type : ColumnType.Text();
            _names = output.Select(o => o.Name).ToArray();
            switch (r.Kind)
            {
                case QualityRuleKind.Range:
                    _min = string.IsNullOrWhiteSpace(r.Min) ? null : Bound.Parse(r.Min, _type.Type);
                    _max = string.IsNullOrWhiteSpace(r.Max) ? null : Bound.Parse(r.Max, _type.Type);
                    break;
                case QualityRuleKind.Pattern: _regex = new Regex($"^(?:{r.Pattern})$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); break;
                case QualityRuleKind.AllowedValues: _allowed = r.Values.Select(v => v.Trim()).ToHashSet(StringComparer.Ordinal); break;
                case QualityRuleKind.Expression:
                    _expr = Expression.Compile(r.Expression!, output.Select(c => new ExprColumn(c.Name, c.Type)).ToList());
                    _exprIx = _expr.Columns.Select(c => Array.FindIndex(_names, n => string.Equals(n, c, StringComparison.OrdinalIgnoreCase))).Where(i => i >= 0).Distinct().ToArray();
                    break;
                case QualityRuleKind.Unique: _seen = new HashSet<string>(StringComparer.Ordinal); break;
            }
        }

        public bool Removes => _r.Severity is QualitySeverity.Reject or QualitySeverity.Quarantine;
        public bool Quarantines => _r.Severity == QualitySeverity.Quarantine;
        public string Name => _r.Name.Length > 0 ? _r.Name : _r.Describe();

        private bool Fail(object? value)
        {
            _failed++;
            if (_samples.Count < MaxSamples) _samples.Add(value is null ? "(empty)" : Text(value));
            return false;
        }

        /// <summary>False when this row breaks the rule (row-level rules only).</summary>
        public bool Observe(object?[] row, DateTime now)
        {
            var v = _ix.Length > 0 ? row[_ix[0]] : null;
            switch (_r.Kind)
            {
                case QualityRuleKind.NotNull:
                    _checked++;
                    return v is null || v is string { Length: 0 } ? Fail(null) : true;
                case QualityRuleKind.Unique:
                {
                    if (_uniqueCapped) return true;
                    _checked++;
                    var key = _r.PreserveKeyText ? StepEngine.Key(row,_ix,true) : string.Join("\u001f", _ix.Select(i => row[i] is null ? "\u0000" : Text(row[i]!)));
                    if (!_seen!.Add(key)) return Fail(_ix.Length == 1 ? v : key.Replace('\u001f', '|'));
                    if (_seen.Count >= MaxUniqueKeys) _uniqueCapped = true;
                    return true;
                }
                case QualityRuleKind.Range:
                    if (v is null) return true; // NotNull is its own rule
                    _checked++;
                    return (_min is not null && Bound.Compare(v, _min) < 0) || (_max is not null && Bound.Compare(v, _max) > 0) ? Fail(v) : true;
                case QualityRuleKind.Pattern:
                {
                    if (v is null) return true;
                    _checked++;
                    bool ok;
                    try { ok = _regex!.IsMatch(Text(v)); } catch (RegexMatchTimeoutException) { ok = false; }
                    return ok || Fail(v);
                }
                case QualityRuleKind.AllowedValues:
                    if (v is null) return true;
                    _checked++;
                    return _allowed!.Contains(Text(v)) || Fail(v);
                case QualityRuleKind.Expression:
                    _checked++;
                    if (CompiledExpression.IsTrue(_expr!.Evaluate(row, Ctx))) return true;
                    _failed++;
                    if (_samples.Count < MaxSamples)
                        _samples.Add(_exprIx.Length == 0 ? "(row)" : string.Join(", ", _exprIx.Take(4).Select(i => $"{_names[i]}={(row[i] is null ? "NULL" : Text(row[i]))}")));
                    return false;
                case QualityRuleKind.DataType:
                    if (v is null || v is string { Length: 0 }) return true;
                    _checked++;
                    return ValueConverter.TryConvert(v, _r.ExpectedType!, null, true, out _, out _) || Fail(v);
                case QualityRuleKind.ReferenceExists:
                    if (_reference is null || _ix.Any(i => row[i] is null)) return true;
                    _checked++;
                    var referenceKey = ReferenceKey(row, _ix,_r.PreserveKeyText);
                    return _reference.Contains(referenceKey) || Fail(referenceKey);
                case QualityRuleKind.Freshness:
                    if (v is null) return true;
                    _checked++;
                    if (_newest is null || Bound.Compare(v, _newest) > 0) _newest = v;
                    return true;
                default:
                    return true;
            }
        }

        public QualityResult Result(long rows, DateTime now)
        {
            var res = new QualityResult { RuleId = _r.Id, Name = _r.Name.Length > 0 ? _r.Name : _r.Describe(), Kind = _r.Kind, Severity = _r.Severity, Checked = _checked, Failed = _failed, Samples = _samples };
            switch (_r.Kind)
            {
                case QualityRuleKind.ReferenceExists when _reference is null:
                    res.Passed = false; res.Failed = 1; res.Detail = $"The reference values of {_r.Reference?.ObjectPath}.{_r.ReferenceColumn} could not be read.";
                    return res;
                case QualityRuleKind.RowCountVariance:
                {
                    res.Checked = rows;
                    if (_in.PreviousRows is not { } prev) { res.Passed = true; res.Detail = $"{rows:N0} rows; no previous successful run to compare with."; return res; }
                    var change = prev == 0 ? (rows == 0 ? 0 : 100.0) : 100.0 * (rows - prev) / prev;
                    res.Passed = Math.Abs(change) <= _r.TolerancePercent;
                    res.Failed = res.Passed ? 0 : 1;
                    res.Detail = $"{rows:N0} rows vs {prev:N0} in the previous successful run ({change:+0.#;-0.#;0}%); allowed ±{_r.TolerancePercent:0.##}%.";
                    return res;
                }
                case QualityRuleKind.SqlCheck:
                {
                    if (!_in.SqlResults.TryGetValue(_r.Id, out var sr)) { res.Passed = false; res.Failed = 1; res.Detail = "The query did not run."; return res; }
                    if (sr.Error is not null || sr.Value is null) { res.Passed = false; res.Failed = 1; res.Detail = $"The query failed: {sr.Error ?? "it returned no number"}."; return res; }
                    decimal? lo = string.IsNullOrWhiteSpace(_r.Min) ? null : decimal.Parse(_r.Min, CultureInfo.InvariantCulture);
                    decimal? hi = string.IsNullOrWhiteSpace(_r.Max) ? null : decimal.Parse(_r.Max, CultureInfo.InvariantCulture);
                    res.Checked = 1;
                    res.Passed = (lo is null || sr.Value >= lo) && (hi is null || sr.Value <= hi);
                    res.Failed = res.Passed ? 0 : 1;
                    res.Detail = $"The query returned {sr.Value}; expected {lo?.ToString(CultureInfo.InvariantCulture) ?? "−∞"} to {hi?.ToString(CultureInfo.InvariantCulture) ?? "+∞"}.";
                    return res;
                }
                case QualityRuleKind.RowCount:
                {
                    var lo = long.Parse(string.IsNullOrWhiteSpace(_r.Min) ? "0" : _r.Min, CultureInfo.InvariantCulture);
                    long? hi = string.IsNullOrWhiteSpace(_r.Max) ? null : long.Parse(_r.Max, CultureInfo.InvariantCulture);
                    res.Checked = rows;
                    res.Passed = rows >= lo && (hi is null || rows <= hi);
                    res.Failed = res.Passed ? 0 : 1;
                    res.Detail = $"{rows:N0} rows; expected {lo:N0}{(hi is null ? " or more" : $" to {hi:N0}")}.";
                    return res;
                }
                case QualityRuleKind.Freshness:
                {
                    if (_newest is null) { res.Passed = false; res.Failed = 1; res.Detail = "No values to measure freshness."; return res; }
                    var newest = _newest is DateTimeOffset o ? o.UtcDateTime : (DateTime)_newest;
                    var age = now - newest;
                    res.Passed = age.TotalHours <= _r.MaxAgeHours;
                    res.Failed = res.Passed ? 0 : 1;
                    res.Detail = $"Newest {_r.Columns[0]} is {Text(_newest)} ({(age.TotalHours < 0 ? "in the future" : $"{age.TotalHours:N1} h old")}); limit {_r.MaxAgeHours:0.##} h.";
                    return res;
                }
            }
            res.Passed = res.FailedPercent <= _r.TolerancePercent && !(res.Failed > 0 && _r.TolerancePercent == 0);
            res.Detail = _checked == 0 ? "No values to check."
                : $"{_failed:N0} of {_checked:N0} rows failed ({res.FailedPercent:0.###}%)" + (_r.TolerancePercent > 0 ? $"; tolerance {_r.TolerancePercent:0.###}%." : ".")
                  + (_uniqueCapped ? $" Checked the first {MaxUniqueKeys:N0} distinct keys only." : "");
            return res;
        }
    }

    /// <summary>Comparable text for reference matching: numbers lose trailing zeros so 7, 7L and 7.00m match.</summary>
    public static string ReferenceKey(object?[] row, int[] indices,bool preserveText=false) =>
        preserveText ? StepEngine.Key(row,indices,true) :
        indices.Length == 1 ? KeyText(row[indices[0]]) : StepEngine.Key(row, indices);

    public static string KeyText(object? v) => v switch
    {
        int or long or short or byte or decimal or double or float => Convert.ToDecimal(v, CultureInfo.InvariantCulture).ToString("0.############################", CultureInfo.InvariantCulture),
        string s => s.Trim(),
        _ => Text(v),
    };

    public static string Text(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };
}

/// <summary>Typed bounds and comparison across the CLR types rows carry.</summary>
internal static class Bound
{
    public static object? Parse(string text, CanonicalType type)
    {
        var t = text.Trim();
        switch (type)
        {
            case CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double:
                return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var d) ? d : null;
            case CanonicalType.Date or CanonicalType.DateTime:
                return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt) ? dt : null;
            case CanonicalType.DateTimeOffset:
                return DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var o) ? o : null;
            case CanonicalType.Boolean:
                return bool.TryParse(t, out var b) ? b : null;
            default:
                return t;
        }
    }

    public static int Compare(object a, object b)
    {
        if (IsNumber(a) && IsNumber(b))
        {
            if (a is double or float || b is double or float) return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));
            return Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
        }
        if (a is DateTimeOffset ao && b is DateTime bd) return ao.UtcDateTime.CompareTo(bd);
        if (a is DateTime ad && b is DateTimeOffset bo) return ad.CompareTo(bo.UtcDateTime);
        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
        return ((IComparable)a).CompareTo(b);
    }

    private static bool IsNumber(object o) => o is int or long or decimal or double or float or short or byte;
}
