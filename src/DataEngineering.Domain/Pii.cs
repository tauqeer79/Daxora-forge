using System.Text;
using System.Text.RegularExpressions;

namespace DataEngineering.Domain;

/// <summary>
/// Replaces personal data with placeholders before text is sent to a model, and puts the real values back into the answer.
/// Covers e-mail addresses, international and UAE phone numbers, Emirates ID numbers, IBANs and payment card numbers
/// (Luhn-checked). Pattern-based: names and free-text addresses are not detected; mark such columns sensitive instead.
/// </summary>
public sealed class PiiRedactor
{
    private static readonly (string Kind, Regex Rx)[] Patterns =
    [
        ("EMAIL", new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled)),
        ("IBAN", new Regex(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){2,7}(?:\s?[A-Z0-9]{1,4})?\b", RegexOptions.Compiled)),
        ("EMIRATES_ID", new Regex(@"\b784[-\s]?\d{4}[-\s]?\d{7}[-\s]?\d\b", RegexOptions.Compiled)),
        ("CARD", new Regex(@"\b(?:\d[ -]?){12,18}\d\b", RegexOptions.Compiled)),
        ("PHONE", new Regex(@"(?:(?<!\w)(?:\+|\\u002[Bb]|00)\d{1,3}[\s\-]?(?:\(?\d{1,4}\)?[\s\-]?){2,4}\d{2,4}(?!\d))|(?:(?<!\d)0(?:5\d|[2-9])[\s\-]?\d{3}[\s\-]?\d{4}(?!\d))", RegexOptions.Compiled)),
    ];

    private readonly Dictionary<string, string> _toPlaceholder = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _toValue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    /// <summary>How many distinct values were replaced.</summary>
    public int Count => _toValue.Count;

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var (kind, rx) in Patterns)
            text = rx.Replace(text, m =>
            {
                if (m.Value.StartsWith('[')) return m.Value;
                if (kind == "CARD" && !Luhn(m.Value)) return m.Value;
                if (kind == "IBAN" && m.Value.Count(char.IsDigit) < 10) return m.Value;
                if (_toPlaceholder.TryGetValue(m.Value, out var p)) return p;
                _counts[kind] = _counts.GetValueOrDefault(kind) + 1;
                p = $"[{kind}_{_counts[kind]}]";
                _toPlaceholder[m.Value] = p;
                _toValue[p] = m.Value;
                return p;
            });
        return text;
    }

    /// <summary>Puts the original values back wherever the model repeated a placeholder.</summary>
    public string Restore(string text)
    {
        if (_toValue.Count == 0 || string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text);
        foreach (var (p, v) in _toValue) sb.Replace(p, v);
        return sb.ToString();
    }

    private static bool Luhn(string s)
    {
        var digits = s.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19) return false;
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }
}
