using System.Globalization;
using System.Runtime.CompilerServices;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

internal static class CalendarDimension
{
    internal static readonly string[] Attributes = ["Calendar_Date","Calendar_Year","Calendar_Quarter","Calendar_Month","Iso_Week_Year","Iso_Week","Iso_Weekday"];

    internal static async IAsyncEnumerable<object?[]> Generate(IAsyncEnumerable<object?[]> input, StepStats stats, int[] columns,
        [EnumeratorCancellation] CancellationToken ct)
    {
        DateOnly? first = null, last = null;
        await foreach (var row in input.WithCancellation(ct))
        {
            stats.In++;
            foreach (var column in columns)
            {
                if (row[column] is null or DBNull) continue;
                var date = row[column] switch {
                    DateTime timestamp => DateOnly.FromDateTime(timestamp),
                    DateOnly day => day,
                    _ => throw new RunFailedException("Calendar dates must be typed before generating a calendar.")
                };
                if (first is null || date < first) first = date;
                if (last is null || date > last) last = date;
            }
        }
        if (first is null) yield break;
        for (var number=first.Value.DayNumber; number<=last!.Value.DayNumber; number++)
        {
            ct.ThrowIfCancellationRequested();
            var day = DateOnly.FromDayNumber(number);
            var timestamp = day.ToDateTime(TimeOnly.MinValue);
            stats.Out++;
            yield return [timestamp, day.Year, (day.Month-1)/3+1, day.Month, ISOWeek.GetYear(timestamp),
                ISOWeek.GetWeekOfYear(timestamp), ((int)day.DayOfWeek+6)%7+1];
        }
    }
}
