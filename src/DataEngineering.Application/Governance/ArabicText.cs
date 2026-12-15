using System.Text;

namespace DataEngineering.Application.Governance;

/// <summary>
/// Just enough Arabic text layout for chart labels: letters take their joined shape (isolated, final, initial, medial),
/// lam-alef becomes its ligature, marks are dropped, and the label is put in visual order (right to left, with Latin
/// words and numbers kept left to right). Pure, so it is tested without drawing.
/// </summary>
public static class ArabicText
{
    // Base letter → first presentation form and how many forms it has (2: joins to the right only; 4: both sides).
    static readonly Dictionary<char, (char First, int Forms)> Shapes = Build();

    static Dictionary<char, (char, int)> Build()
    {
        var d = new Dictionary<char, (char, int)>();
        var next = 0xFE80;
        void Add(char c, int forms) { d[c] = ((char)next, forms); next += forms; }
        Add('\u0621', 1);
        foreach (var c in "\u0622\u0623\u0624\u0625") Add(c, 2);
        Add('\u0626', 4); Add('\u0627', 2); Add('\u0628', 4); Add('\u0629', 2);
        foreach (var c in "\u062A\u062B\u062C\u062D\u062E") Add(c, 4);
        foreach (var c in "\u062F\u0630\u0631\u0632") Add(c, 2);
        foreach (var c in "\u0633\u0634\u0635\u0636\u0637\u0638\u0639\u063A\u0641\u0642\u0643\u0644\u0645\u0646\u0647") Add(c, 4);
        Add('\u0648', 2); Add('\u0649', 2); Add('\u064A', 4);
        // Persian and Urdu letters (Arabic Presentation Forms-A).
        foreach (var (c, first, forms) in new[] { ('\u067E', 0xFB56, 4), ('\u0679', 0xFB66, 4), ('\u0686', 0xFB7A, 4), ('\u0688', 0xFB88, 2), ('\u0698', 0xFB8A, 2),
                     ('\u0691', 0xFB8C, 2), ('\u06A9', 0xFB8E, 4), ('\u06AF', 0xFB92, 4), ('\u06BA', 0xFB9E, 2), ('\u06BE', 0xFBAA, 4), ('\u06CC', 0xFBFC, 4) })
            d[c] = ((char)first, forms);
        return d;
    }

    /// <summary>
    /// Letters the embedded font has no shapes for, drawn with the nearest letter that it has: Urdu heh goal (ہ) as heh (ه),
    /// yeh barree (ے) as alef maksura (ى). Readable, but not typographically exact.
    /// </summary>
    static char Nearest(char c) => c switch { '\u06C1' => '\u0647', '\u06D2' => '\u0649', _ => c };

    public static bool IsArabic(char c) => c is >= '\u0600' and <= '\u06FF' or >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF';
    public static bool IsHebrew(char c) => c is >= '\u0590' and <= '\u05FF';
    static bool IsMark(char c) => c is >= 'ً' and <= 'ٟ' or 'ٰ';
    static bool JoinsLeft(char c) => c == 'ـ' || Shapes.TryGetValue(c, out var s) && s.Forms == 4;
    static bool Joins(char c) => c == 'ـ' || Shapes.TryGetValue(c, out var s) && s.Forms >= 2;

    /// <summary>Joined shapes, logical order.</summary>
    public static string Shape(string s)
    {
        var chars = s.Where(c => !IsMark(c)).Select(Nearest).ToArray();
        var sb = new StringBuilder();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            var prevJoins = i > 0 && JoinsLeft(chars[i - 1]);
            if (c == 'ل' && i + 1 < chars.Length && "آأإا".IndexOf(chars[i + 1]) is var k and >= 0)
            {
                sb.Append((char)(0xFEF5 + k * 2 + (prevJoins ? 1 : 0)));
                i++;
                continue;
            }
            if (!Shapes.TryGetValue(c, out var shape)) { sb.Append(c); continue; }
            var nextJoins = i + 1 < chars.Length && Joins(chars[i + 1]) && shape.Forms == 4;
            var form = shape.Forms switch
            {
                1 => 0,
                2 => prevJoins ? 1 : 0,
                _ => (prevJoins, nextJoins) switch { (false, false) => 0, (true, false) => 1, (false, true) => 2, _ => 3 },
            };
            sb.Append((char)(shape.First + form));
        }
        return sb.ToString();
    }

    enum Dir { L, R, N }
    static Dir Of(char c) => (IsArabic(c) || IsHebrew(c)) && !(c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9') ? Dir.R : char.IsLetterOrDigit(c) ? Dir.L : Dir.N;
    public static bool HasRtl(string s) => s.Any(c => Of(c) == Dir.R);

    /// <summary>Shaped text in the order it is drawn left to right. Text without Arabic letters is returned as it is.</summary>
    public static string Visual(string logical)
    {
        if (!logical.Any(c => Of(c) == Dir.R)) return logical;
        var s = Shape(logical);
        var dirs = s.Select(Of).ToArray();
        // A neutral between two left-to-right characters stays with them; any other neutral follows the right-to-left paragraph.
        for (var i = 0; i < s.Length; i++)
        {
            if (dirs[i] != Dir.N) continue;
            int a = i - 1, b = i + 1;
            while (a >= 0 && dirs[a] == Dir.N) a--;
            while (b < s.Length && dirs[b] == Dir.N) b++;
            dirs[i] = a >= 0 && b < s.Length && dirs[a] == Dir.L && dirs[b] == Dir.L ? Dir.L : Dir.R;
        }
        var runs = new List<string>();
        for (var i = 0; i < s.Length;)
        {
            var j = i;
            while (j < s.Length && dirs[j] == dirs[i]) j++;
            var run = s[i..j];
            runs.Add(dirs[i] == Dir.R ? new string(run.Reverse().Select(Mirror).ToArray()) : run);
            i = j;
        }
        runs.Reverse();
        return string.Concat(runs);
    }

    static char Mirror(char c) => c switch { '(' => ')', ')' => '(', '[' => ']', ']' => '[', '<' => '>', '>' => '<', _ => c };
}
