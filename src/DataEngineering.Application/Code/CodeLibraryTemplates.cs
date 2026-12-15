using DataEngineering.Domain;

namespace DataEngineering.Application.Code;

public static class CodeLibraryTemplates
{
    public sealed record Template(string Title, CodeLanguage Lang, string Name, string Description, string Code);
    public static IReadOnlyList<Template> Templates { get; } =
    [
        new("UAE mobile numbers", CodeLanguage.Python, "lib_uae_phone", "Cleans UAE mobile numbers to +9715XXXXXXXX",
            "\"\"\"UAE mobile numbers: '050 123 4567', '+971501234567', '00971-50-1234567' -> '+971501234567'.\"\"\"\nimport re\n\n\ndef clean_mobile(value):\n    if value is None:\n        return None\n    d = re.sub(r\"\\D\", \"\", str(value))\n    if d.startswith(\"00971\"):\n        d = d[5:]\n    elif d.startswith(\"971\"):\n        d = d[3:]\n    d = d.lstrip(\"0\")\n    return \"+971\" + d if len(d) == 9 and d.startswith(\"5\") else None\n"),
        new("Emirates ID check", CodeLanguage.Python, "lib_uae_id", "Formats and checks Emirates ID numbers (784-YYYY-NNNNNNN-C)",
            "\"\"\"Emirates ID: '784198712345671' or '784-1987-1234567-1' -> '784-1987-1234567-1', or None when invalid (Luhn check).\"\"\"\nimport re\n\n\ndef clean_emirates_id(value):\n    if value is None:\n        return None\n    d = re.sub(r\"\\D\", \"\", str(value))\n    if len(d) != 15 or not d.startswith(\"784\"):\n        return None\n    total = 0\n    for i, ch in enumerate(reversed(d)):\n        n = int(ch) * (2 if i % 2 else 1)\n        total += n - 9 if n > 9 else n\n    if total % 10:\n        return None\n    return f\"{d[:3]}-{d[3:7]}-{d[7:14]}-{d[14]}\"\n"),
        new("Name normalising (Arabic and English)", CodeLanguage.Python, "lib_names", "Trims, fixes spacing and case, unifies Arabic letter forms",
            "\"\"\"Names: trims, single spaces, Title Case for English, unified Arabic letter forms (أ إ آ -> ا, ة -> ه, ى -> ي).\"\"\"\nimport re\n\n\ndef clean_name(value):\n    if value is None:\n        return None\n    s = re.sub(r\"\\s+\", \" \", str(value)).strip()\n    if re.search(r\"[\\u0600-\\u06FF]\", s):\n        s = re.sub(\"[\\u0623\\u0625\\u0622]\", \"\\u0627\", s).replace(\"\\u0629\", \"\\u0647\").replace(\"\\u0649\", \"\\u064A\")\n        return s\n    return s.title()\n"),
        new("Price bands", CodeLanguage.Python, "lib_bands", "Puts amounts into bands for reports",
            "\"\"\"Price bands for reports.\"\"\"\n\n\ndef price_band(value):\n    if value is None:\n        return None\n    v = float(value)\n    if v < 1_000_000:\n        return \"Under 1M\"\n    if v < 5_000_000:\n        return \"1M-5M\"\n    return \"5M+\"\n"),
        new("Valid rows filter", CodeLanguage.Sql, "Valid transactions", "Keeps rows with an id, a date and a positive value",
            "SELECT *\nFROM input\nWHERE TransactionNumber IS NOT NULL\n  AND InstanceDate >= '2000-01-01'\n  AND TransValue > 0"),
        new("Monthly totals", CodeLanguage.Sql, "Monthly totals", "Count and sum per month",
            "SELECT DATE_TRUNC('month', InstanceDate) AS Month,\n       COUNT(*)        AS Transactions,\n       SUM(TransValue) AS TotalValue\nFROM input\nGROUP BY DATE_TRUNC('month', InstanceDate)\nORDER BY Month"),
        new("Find duplicates", CodeLanguage.Sql, "Duplicate ids", "Ids that appear more than once",
            "SELECT TransactionNumber, COUNT(*) AS Copies\nFROM input\nGROUP BY TransactionNumber\nHAVING COUNT(*) > 1\nORDER BY Copies DESC"),
        new("Top 10 by value", CodeLanguage.Sql, "Top 10 areas by value", "The ten largest groups",
            "SELECT Area, SUM(TransValue) AS TotalValue, COUNT(*) AS Transactions\nFROM input\nGROUP BY Area\nORDER BY TotalValue DESC\nLIMIT 10"),
    ];
}
