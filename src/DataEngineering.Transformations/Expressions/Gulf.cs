using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DataEngineering.Transformations.Expressions;

/// <summary>
/// Gulf calendar: Hijri dates (Umm al-Qura, the calendar used in the UAE and Saudi Arabia), Ramadan, UAE public holidays
/// and the UAE weekend. Islamic holidays follow the Umm al-Qura calendar; the official dates are confirmed by moon
/// sighting and can differ by a day, and the Cabinet sometimes moves holidays, so treat them as the expected dates.
/// </summary>
public static class GulfCalendar
{
    private static readonly UmAlQuraCalendar Hijri = new();
    public static readonly string[] MonthsEn = ["Muharram", "Safar", "Rabi al-Awwal", "Rabi al-Thani", "Jumada al-Ula", "Jumada al-Akhirah", "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhu al-Qadah", "Dhu al-Hijjah"];
    public static readonly string[] MonthsAr = ["محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة", "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة"];

    /// <summary>(year, month, day) in the Hijri calendar, or null outside 1900–2077 (the calendar's range).</summary>
    public static (int Year, int Month, int Day)? ToHijri(DateTime d)
    {
        if (d < Hijri.MinSupportedDateTime || d > Hijri.MaxSupportedDateTime) return null;
        return (Hijri.GetYear(d), Hijri.GetMonth(d), Hijri.GetDayOfMonth(d));
    }

    public static bool IsRamadan(DateTime d) => ToHijri(d) is { Month: 9 };

    /// <summary>Saturday–Sunday from 2022 (the federal change of 1 January 2022); Friday–Saturday before.</summary>
    public static bool IsWeekend(DateTime d) => d.Date >= new DateTime(2022, 1, 1)
        ? d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
        : d.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;

    /// <summary>The UAE public holiday on this date (English name), or null.</summary>
    /// <summary>The holiday name with official corrections applied first (yyyy-MM-dd → name, "" = not a holiday).</summary>
    public static string? HolidayName(DateTime d, IReadOnlyDictionary<string, string>? official) =>
        official is not null && official.TryGetValue(d.ToString("yyyy-MM-dd"), out var name) ? (name.Length == 0 ? null : name) : HolidayName(d);

    public static bool IsWorkingDay(DateTime d, IReadOnlyDictionary<string, string>? official) => !IsWeekend(d) && HolidayName(d, official) is null;

    public static long WorkingDays(DateTime start, DateTime end, IReadOnlyDictionary<string, string>? official)
    {
        long n = 0;
        for (var d = start.Date; d <= end.Date && n < 100_000; d = d.AddDays(1)) if (IsWorkingDay(d, official)) n++;
        return n;
    }

    public static string? HolidayName(DateTime d)
    {
        d = d.Date;
        if (d.Month == 1 && d.Day == 1) return "New Year's Day";
        if (d.Month == 12 && d.Day == 1 && d.Year >= 2015) return "Commemoration Day";
        if (d.Month == 12 && d.Day is 2 or 3) return "National Day";
        if (ToHijri(d) is not { } h) return null;
        return (h.Month, h.Day) switch
        {
            (10, >= 1 and <= 3) => "Eid al-Fitr",
            (12, 9) => "Arafat Day",
            (12, >= 10 and <= 12) => "Eid al-Adha",
            (1, 1) => "Islamic New Year",
            (3, 12) => "Prophet's Birthday",
            _ => null,
        };
    }

    public static bool IsHoliday(DateTime d) => HolidayName(d) is not null;
    public static bool IsWorkingDay(DateTime d) => !IsWeekend(d) && !IsHoliday(d);

    /// <summary>Working days from start to end, both included (0 when end is before start).</summary>
    public static long WorkingDays(DateTime start, DateTime end)
    {
        long n = 0;
        for (var d = start.Date; d <= end.Date && n < 100_000; d = d.AddDays(1)) if (IsWorkingDay(d)) n++;
        return n;
    }
}

/// <summary>UAE identifiers and names: Emirates ID, mobile numbers, TRN, IBAN, emirate names, Arabic text for matching.</summary>
public static class UaeChecks
{
    private static string Digits(string s) => new(s.Where(char.IsAsciiDigit).ToArray());

    /// <summary>784-YYYY-NNNNNNN-C: 15 digits, starts with 784, last digit is a Luhn check digit.</summary>
    public static bool IsEmiratesId(string s)
    {
        if (Regex.IsMatch(s, @"[^\d\s-]")) return false;
        var d = Digits(s);
        if (d.Length != 15 || !d.StartsWith("784")) return false;
        var sum = 0;
        for (var i = 0; i < 15; i++)
        {
            var x = d[14 - i] - '0';
            if (i % 2 == 1) { x *= 2; if (x > 9) x -= 9; }
            sum += x;
        }
        return sum % 10 == 0;
    }

    /// <summary>A UAE mobile number in any common form (050…, +971 50…, 00971…, 971…) as +9715XXXXXXXX; null when it is not one.</summary>
    public static string? Mobile(string s)
    {
        if (Regex.IsMatch(s, @"[^\d\s+()\-.]")) return null;
        var d = Digits(s);
        if (d.StartsWith("00971")) d = d[5..]; else if (d.StartsWith("971")) d = d[3..];
        if (d.StartsWith('0')) d = d[1..];
        return Regex.IsMatch(d, "^5[0245689]\\d{7}$") ? "+971" + d : null;
    }

    /// <summary>VAT Tax Registration Number: 15 digits starting 100.</summary>
    public static bool IsTrn(string s) { var d = Digits(s); return !Regex.IsMatch(s, @"[^\d\s-]") && d.Length == 15 && d.StartsWith("100"); }

    /// <summary>ISO 13616 check (mod 97); UAE IBANs (AE) must be 23 characters.</summary>
    public static bool IsIban(string s)
    {
        var v = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (!Regex.IsMatch(v, "^[A-Z]{2}\\d{2}[A-Z0-9]{10,30}$")) return false;
        if (v.StartsWith("AE") && v.Length != 23) return false;
        var re = v[4..] + v[..4];
        var rem = 0;
        foreach (var ch in re)
        {
            var part = char.IsDigit(ch) ? (ch - '0').ToString() : (ch - 'A' + 10).ToString();
            foreach (var c in part) rem = (rem * 10 + (c - '0')) % 97;
        }
        return rem == 1;
    }

    private static readonly (string Name, string[] Variants)[] Emirates =
    [
        ("Abu Dhabi", ["abu dhabi", "abudhabi", "abu-dhabi", "auh", "ad", "أبوظبي", "ابوظبي", "أبو ظبي", "ابو ظبي"]),
        ("Dubai", ["dubai", "dxb", "dbx", "dubay", "دبي"]),
        ("Sharjah", ["sharjah", "sharja", "shj", "الشارقة", "الشارقه", "شارقة"]),
        ("Ajman", ["ajman", "ajm", "عجمان"]),
        ("Umm Al Quwain", ["umm al quwain", "umm al-quwain", "umm alquwain", "umm al qaiwain", "uaq", "ام القيوين", "أم القيوين"]),
        ("Ras Al Khaimah", ["ras al khaimah", "ras al-khaimah", "ras alkhaimah", "rak", "رأس الخيمة", "راس الخيمة", "راس الخيمه"]),
        ("Fujairah", ["fujairah", "fujeirah", "fujaira", "fuj", "الفجيرة", "الفجيره"]),
    ];

    /// <summary>The standard English name of an emirate from any spelling, code or Arabic name; null when not recognised.</summary>
    public static string? Emirate(string s)
    {
        var k = Regex.Replace(s.Trim().ToLowerInvariant().Replace("emirate of", "").Replace("إمارة", "").Replace("امارة", ""), @"\s+", " ").Trim().Trim('.', ',');
        foreach (var (name, variants) in Emirates) if (variants.Contains(k)) return name;
        return null;
    }

    /// <summary>
    /// Arabic text made comparable: diacritics and tatweel removed, alef forms (أ إ آ ٱ) to ا, ة to ه, ى to ي,
    /// Arabic-Indic digits to 0-9, spaces collapsed. "مُحمّد" and "محمد" become equal.
    /// </summary>
    public static string ArabicNormalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormC))
        {
            if (c is >= 'ً' and <= 'ٟ' || c is 'ٰ' or 'ـ') continue;   // tashkeel, superscript alef, tatweel
            sb.Append(c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ؤ' => 'و',
                'ئ' => 'ي',
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                _ => c,
            });
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }
}

internal static partial class Functions
{
    static Functions()
    {
        static object? Hij(DateTime d, Func<(int Year, int Month, int Day), object> f) => GulfCalendar.ToHijri(d) is { } h ? f(h) : null;
        Node DateFn(List<Node> a, int p, ExprType t, Func<DateTime, object?> f) { DateArg(a[0], p); return Make(t, a, v => f((DateTime)v[0]!)); }
        // Holiday functions read the official corrections from the run's context.
        Node DateCtx(List<Node> a, int p, ExprType t, Func<DateTime, EvalContext, object?> f)
        { DateArg(a[0], p); return new Node { Kind = "fn", Type = t, Children = a, Fn = (r, c) => a[0].Eval(r, c) is DateTime d ? f(d, c) : null }; }

        Table["HIJRI_YEAR"] = (1, 1, (a, p) => DateFn(a, p, ExprType.Int, d => Hij(d, h => (long)h.Year)), "HIJRI_YEAR(date) — Umm al-Qura year, e.g. 1447");
        Table["HIJRI_MONTH"] = (1, 1, (a, p) => DateFn(a, p, ExprType.Int, d => Hij(d, h => (long)h.Month)), "HIJRI_MONTH(date) — 1 Muharram … 9 Ramadan … 12 Dhu al-Hijjah");
        Table["HIJRI_DAY"] = (1, 1, (a, p) => DateFn(a, p, ExprType.Int, d => Hij(d, h => (long)h.Day)), "HIJRI_DAY(date)");
        Table["HIJRI_DATE"] = (1, 1, (a, p) => DateFn(a, p, ExprType.String, d => Hij(d, h => $"{h.Year:0000}-{h.Month:00}-{h.Day:00}")), "HIJRI_DATE(date) — text yyyy-MM-dd in the Hijri calendar");
        Table["HIJRI_MONTH_NAME"] = (1, 2, (a, p) =>
        {
            if (a.Count == 2) Lit(a[1], p, "en", "ar");
            var ar = a.Count == 2 && ((string)a[1].Value!).Equals("ar", StringComparison.OrdinalIgnoreCase);
            return DateFn(a.Take(1).ToList(), p, ExprType.String, d => Hij(d, h => (ar ? GulfCalendar.MonthsAr : GulfCalendar.MonthsEn)[h.Month - 1]));
        }, "HIJRI_MONTH_NAME(date [, 'en'|'ar'])");
        Table["IS_RAMADAN"] = (1, 1, (a, p) => DateFn(a, p, ExprType.Bool, d => GulfCalendar.ToHijri(d) is null ? null : GulfCalendar.IsRamadan(d)), "IS_RAMADAN(date)");
        Table["IS_UAE_WEEKEND"] = (1, 1, (a, p) => DateFn(a, p, ExprType.Bool, d => GulfCalendar.IsWeekend(d)), "IS_UAE_WEEKEND(date) — Sat–Sun from 2022, Fri–Sat before");
        Table["IS_UAE_HOLIDAY"] = (1, 1, (a, p) => DateCtx(a, p, ExprType.Bool, (d, c) => GulfCalendar.HolidayName(d, c.Holidays) is not null), "IS_UAE_HOLIDAY(date) — public holidays: official dates from Admin › Organisation first, otherwise the Umm al-Qura calendar");
        Table["UAE_HOLIDAY_NAME"] = (1, 1, (a, p) => DateCtx(a, p, ExprType.String, (d, c) => GulfCalendar.HolidayName(d, c.Holidays)), "UAE_HOLIDAY_NAME(date) — e.g. 'Eid al-Fitr', NULL on other days");
        Table["IS_UAE_WORKING_DAY"] = (1, 1, (a, p) => DateCtx(a, p, ExprType.Bool, (d, c) => GulfCalendar.IsWorkingDay(d, c.Holidays)), "IS_UAE_WORKING_DAY(date) — not a weekend or public holiday");
        Table["UAE_WORKING_DAYS"] = (2, 2, (a, p) => { DateArg(a[0], p); DateArg(a[1], p); return new Node { Kind = "fn", Type = ExprType.Int, Children = a, Fn = (r, c) => a[0].Eval(r, c) is DateTime x && a[1].Eval(r, c) is DateTime y ? GulfCalendar.WorkingDays(x, y, c.Holidays) : null }; }, "UAE_WORKING_DAYS(start, end) — working days, both dates included");

        Table["IS_EMIRATES_ID"] = (1, 1, (a, p) => Make(ExprType.Bool, a, v => UaeChecks.IsEmiratesId(Values.Text(v[0]!))), "IS_EMIRATES_ID(text) — 784-YYYY-NNNNNNN-C with a valid check digit");
        Table["IS_UAE_MOBILE"] = (1, 1, (a, p) => Make(ExprType.Bool, a, v => UaeChecks.Mobile(Values.Text(v[0]!)) is not null), "IS_UAE_MOBILE(text) — 05x / +971 5x / 00971 5x");
        Table["UAE_MOBILE"] = (1, 1, (a, p) => Make(ExprType.String, a, v => UaeChecks.Mobile(Values.Text(v[0]!))), "UAE_MOBILE(text) — the number as +9715XXXXXXXX, NULL when not a UAE mobile");
        Table["IS_UAE_TRN"] = (1, 1, (a, p) => Make(ExprType.Bool, a, v => UaeChecks.IsTrn(Values.Text(v[0]!))), "IS_UAE_TRN(text) — VAT registration number, 15 digits starting 100");
        Table["IS_IBAN"] = (1, 1, (a, p) => Make(ExprType.Bool, a, v => UaeChecks.IsIban(Values.Text(v[0]!))), "IS_IBAN(text) — check digits valid (AE IBANs: 23 characters)");
        Table["EMIRATE"] = (1, 1, (a, p) => Make(ExprType.String, a, v => UaeChecks.Emirate(Values.Text(v[0]!))), "EMIRATE(text) — 'DXB', 'دبي', 'dubai ' → 'Dubai'; NULL when not an emirate");
        Table["ARABIC_NORMALIZE"] = (1, 1, (a, p) => Str1(a, p, UaeChecks.ArabicNormalize), "ARABIC_NORMALIZE(text) — removes diacritics, unifies alef/ta marbuta/ya, for matching names");
    }
}
