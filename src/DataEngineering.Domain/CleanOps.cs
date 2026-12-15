using System.Globalization;
using System.Text;

namespace DataEngineering.Domain;

/// <summary>One-click text cleansing options of the Clean step, applied in the order of <see cref="All"/>, before find/replace and case.</summary>
public static class CleanOps
{
    public const string LineBreaks = "linebreaks", CollapseSpaces = "collapse-spaces", AllSpaces = "all-spaces", Punctuation = "punctuation",
        Digits = "digits", Letters = "letters", Accents = "accents", Arabic = "arabic", Phone = "phone", Email = "email", EmptyToNull = "empty-null";

    public static readonly string[] All = [LineBreaks, Accents, Arabic, Punctuation, Digits, Letters, Phone, Email, AllSpaces, CollapseSpaces, EmptyToNull];

    public static string Label(string op) => op switch
    {
        LineBreaks => "Line breaks and tabs → space",
        CollapseSpaces => "Several spaces → one",
        AllSpaces => "Remove all spaces",
        Punctuation => "Remove punctuation",
        Digits => "Remove numbers",
        Letters => "Remove letters (keep numbers)",
        Accents => "Remove accents (é → e)",
        Arabic => "Standardise Arabic (diacritics, أ/إ/آ → ا, ة → ه, ى → ي)",
        Phone => "Phone: digits only, keep a leading +",
        Email => "Email: lower case, no spaces",
        EmptyToNull => "Empty text → NULL",
        _ => op,
    };

    public static string? Apply(string v, IReadOnlyCollection<string> ops)
    {
        foreach (var op in All)
        {
            if (!ops.Contains(op)) continue;
            v = op switch
            {
                LineBreaks => Map(v, c => c is '\r' or '\n' or '\t' ? ' ' : c),
                Accents => StripMarks(v),
                Arabic => FuzzyArabic(v),
                Punctuation => Map(v, c => char.IsPunctuation(c) || char.IsSymbol(c) ? '\0' : c),
                Digits => Map(v, c => char.IsDigit(c) ? '\0' : c),
                Letters => Map(v, c => char.IsLetter(c) ? '\0' : c),
                Phone => Phone_(v),
                Email => Map(v.ToLowerInvariant(), c => char.IsWhiteSpace(c) ? '\0' : c),
                AllSpaces => Map(v, c => char.IsWhiteSpace(c) ? '\0' : c),
                CollapseSpaces => System.Text.RegularExpressions.Regex.Replace(v, @"\s{2,}", " "),
                _ => v,
            };
        }
        return ops.Contains(EmptyToNull) && v.Trim().Length == 0 ? null : v;
    }

    /// <summary>Title Case (each word capitalised, rest lower), culture-invariant.</summary>
    public static string Title(string v) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(v.ToLowerInvariant());

    private static string Map(string v, Func<char, char> f)
    {
        var sb = new StringBuilder(v.Length);
        foreach (var ch in v) { var c = f(ch); if (c != '\0') sb.Append(c); }
        return sb.ToString();
    }

    private static string StripMarks(string v)
    {
        var d = v.Normalize(NormalizationForm.FormD);
        return Map(d, c => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark && c is < 'ً' or > 'ٟ' ? '\0' : c).Normalize(NormalizationForm.FormC);
    }

    private static string FuzzyArabic(string v) => Map(v, c => c switch
    {
        'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
        'ة' => 'ه',
        'ى' => 'ي',
        'ـ' => '\0',
        >= 'ً' and <= 'ٟ' or 'ٰ' => '\0', // tashkeel
        _ => c,
    });

    private static string Phone_(string v)
    {
        var t = v.Trim();
        var plus = t.StartsWith('+') || t.StartsWith("00");
        var digits = Map(t, c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : '\0'); // Arabic-Indic digits too
        if (t.StartsWith("00") && digits.StartsWith("00")) digits = digits[2..];
        return plus && digits.Length > 0 ? "+" + digits : digits;
    }
}
