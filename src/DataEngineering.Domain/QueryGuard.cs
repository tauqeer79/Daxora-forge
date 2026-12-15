namespace DataEngineering.Domain;

/// <summary>
/// Accepts only a single read-only SELECT (or WITH … SELECT). Comments and string literals are ignored
/// when scanning for statement keywords. Database permissions remain the real control: run sources
/// with an account that can only read.
/// </summary>
public static class QueryGuard
{
    private static readonly string[] Forbidden =
        ["INSERT", "UPDATE", "DELETE", "MERGE", "DROP", "ALTER", "CREATE", "TRUNCATE", "EXEC", "EXECUTE", "GRANT", "REVOKE", "DENY",
         "INTO", "CALL", "BEGIN", "COMMIT", "ROLLBACK", "DECLARE", "SET", "USE", "BACKUP", "RESTORE", "SHUTDOWN", "KILL", "OPENROWSET", "OPENQUERY", "BULK"];

    public static string Validate(string? query)
    {
        var q = (query ?? "").Trim().TrimEnd(';').Trim();
        if (q.Length == 0) throw new ArgumentException("The query is empty.");
        if (q.Length > 20_000) throw new ArgumentException("The query is longer than 20,000 characters.");
        var code = StripLiteralsAndComments(q);
        if (code.Contains(';')) throw new ArgumentException("Only one statement is allowed (remove ';').");
        var words = System.Text.RegularExpressions.Regex.Matches(code.ToUpperInvariant(), "[A-Z_]+").Select(m => m.Value).ToList();
        if (words.Count == 0 || words[0] is not ("SELECT" or "WITH")) throw new ArgumentException("The query must start with SELECT or WITH.");
        var bad = words.FirstOrDefault(w => Forbidden.Contains(w));
        if (bad is not null) throw new ArgumentException($"'{bad}' is not allowed in a source query; only read-only SELECT statements are accepted.");
        return q;
    }

    private static string StripLiteralsAndComments(string s)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\'')
            {
                i++;
                while (i < s.Length)
                {
                    if (s[i] == '\'') { if (i + 1 < s.Length && s[i + 1] == '\'') { i += 2; continue; } break; }
                    i++;
                }
                sb.Append(" '' ");
                continue;
            }
            if (s[i] == '-' && i + 1 < s.Length && s[i + 1] == '-') { while (i < s.Length && s[i] != '\n') i++; sb.Append(' '); continue; }
            if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') { var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = end < 0 ? s.Length : end + 1; sb.Append(' '); continue; }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
