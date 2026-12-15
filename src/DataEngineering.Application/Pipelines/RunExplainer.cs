using System.Globalization;
using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

public enum ExplainTone { Good, Info, Warn, Bad }

/// <summary>A fixed English word inside a sentence's values (a status, a role) that the screen translates; names are plain strings and stay as written.</summary>
public sealed record ExplainWord(string English) { public override string ToString() => English; }

/// <summary>
/// One sentence as an English template ({0}, {1}…) plus its values, so screens can show it in the user's language.
/// Values may be numbers, text or <see cref="TimeSpan"/>s (durations are formatted by whoever renders the sentence).
/// </summary>
public sealed record ExplainPoint(ExplainTone Tone, string Format, IReadOnlyList<object?> Args)
{
    public ExplainPoint(ExplainTone tone, string text) : this(tone, text.Replace("{", "{{").Replace("}", "}}"), []) { }
    /// <summary>The sentence in English.</summary>
    public string Text => RunExplainer.Fill(Format, Args, RunExplainer.Time);
}

public sealed record RunExplanation(ExplainPoint Head, ExplainTone Tone, IReadOnlyList<ExplainPoint> Points)
{
    public string Headline => Head.Text;
}

/// <summary>
/// "What happened and why" for one run, in plain words, from facts only: the run's own numbers and error, its log, and
/// the same pipeline's recent runs (median duration and rows). No AI: every sentence can be traced to a number.
/// </summary>
public static class RunExplainer
{
    private static readonly Regex RejectLine = new(@"rejected: column (?<col>[^:]+):", RegexOptions.IgnoreCase);

    /// <summary>Known causes: words in the error → the meaning, in plain English (also the translation key).</summary>
    public static readonly (string[] Words, string Meaning)[] Causes =
    [
        (["Login failed", "authentication failed", "password authentication", "ORA-01017", "Access denied for user", "invalid username/password"],
            "The database refused the login. The password may have changed, expired or been locked; update the connection in Data Sources."),
        (["permission was denied", "permission denied", "not have permission", "insufficient privileges", "ORA-01031", "command denied"],
            "The connection's account is not allowed to do this (read the table, create or write the target). Ask the DBA for the missing permission."),
        (["timeout", "timed out", "Execution Timeout Expired"],
            "A server did not answer in time. The source or destination was busy or slow; try a quieter time, a longer timeout, or an incremental load."),
        (["deadlock"], "The destination was locked by another process at the same moment (deadlock). Usually a re-run succeeds; if it repeats, schedule away from other loads to the same table."),
        (["could not open a connection", "network-related", "No such host", "Connection refused", "actively refused", "Name or service not known", "Unable to connect", "TNS:"],
            "The agent could not reach the server. Check that the server is up, its address, and the firewall between the agent and the server."),
        (["disk full", "no space left", "There is not enough space", "log file for database", "ORA-01653", "ORA-01654"],
            "The destination ran out of space (disk, tablespace or transaction log). A DBA needs to add space."),
        (["OutOfMemory", "out of memory", "Insufficient memory"], "The agent ran out of memory. Load in smaller pieces (incremental or partitioned), or give the agent server more memory."),
        (["duplicate key", "PRIMARY KEY constraint", "UNIQUE KEY constraint", "Cannot insert duplicate", "unique constraint", "Duplicate entry"],
            "The load tried to insert a key that is already in the table, or the source has the same key twice."),
        (["String or binary data", "truncated", "value too large", "too long"], "A text value is longer than its destination column."),
        (["Quality rule(s) failed"], "A data-quality rule set to Fail stopped the load before anything was written."),
        (["Reconciliation failed"], "The destination totals did not match what was sent, so the load was rolled back."),
        (["Invalid column name", "does not exist in the source", "missing from the source", "column not found", "schema drift"],
            "The source table's columns no longer match the pipeline (a column was renamed, removed or changed type)."),
        (["cancel"], "Someone cancelled the run, or the agent was stopped."),
    ];

    private static ExplainPoint P(ExplainTone tone, string format, params object?[] args) => new(tone, format, args);

    public static RunExplanation Explain(RunRecord run, IReadOnlyList<RunRecord> history, IReadOnlyList<RunLogEntry> log)
    {
        var pts = new List<ExplainPoint>();
        var past = history.Where(r => r.Id != run.Id && r.PipelineId == run.PipelineId && r.Status == RunStatus.Succeeded && r.Duration is not null && r.BackfillId is null)
            .OrderByDescending(r => r.EndedAt).Take(20).ToList();
        var dur = run.Duration;
        ExplainPoint head; ExplainTone tone;

        switch (run.Status)
        {
            case RunStatus.Succeeded:
                head = run.RowsUpdated > 0
                    ? P(ExplainTone.Good, "Succeeded in {0}: read {1:N0} row(s), wrote {2:N0} ({3:N0} new, {4:N0} updated).", dur, run.RowsRead, run.RowsWritten, run.RowsInserted, run.RowsUpdated)
                    : P(ExplainTone.Good, "Succeeded in {0}: read {1:N0} row(s), wrote {2:N0}.", dur, run.RowsRead, run.RowsWritten);
                tone = run.RowsRejected > 0 ? ExplainTone.Warn : ExplainTone.Good;
                break;
            case RunStatus.Failed:
                head = (run.FailedStep.Length > 0, dur is not null) switch
                {
                    (true, true) => P(ExplainTone.Bad, "Failed at '{0}' after {1}. Nothing was written: loads are all-or-nothing.", run.FailedStep, dur),
                    (true, false) => P(ExplainTone.Bad, "Failed at '{0}'. Nothing was written: loads are all-or-nothing.", run.FailedStep),
                    (false, true) => P(ExplainTone.Bad, "Failed after {0}. Nothing was written: loads are all-or-nothing.", dur),
                    _ => P(ExplainTone.Bad, "Failed. Nothing was written: loads are all-or-nothing."),
                };
                tone = ExplainTone.Bad;
                var cause = Causes.FirstOrDefault(c => c.Words.Any(w => run.Error.Contains(w, StringComparison.OrdinalIgnoreCase)));
                pts.Add(cause.Meaning is not null ? P(ExplainTone.Bad, Escape(cause.Meaning)) : P(ExplainTone.Bad, "The error was: {0}", First(run.Error)));
                if (cause.Meaning is not null && run.Error.Length > 0) pts.Add(P(ExplainTone.Info, "Exact error: {0}", First(run.Error)));
                break;
            case RunStatus.Cancelled:
                head = P(ExplainTone.Warn, "Cancelled before it finished; nothing was written."); tone = ExplainTone.Warn; break;
            case RunStatus.Queued:
                head = P(ExplainTone.Info, "Waiting for an agent (queued {0} ago).", DateTimeOffset.UtcNow - run.QueuedAt); tone = ExplainTone.Info;
                pts.Add(P(ExplainTone.Info, "It starts as soon as an agent is free. If it waits long, all agents are busy or offline (Runtime Settings shows them)."));
                return new(head, tone, pts);
            default:
                head = P(ExplainTone.Info, "Running: {0} — {1:N0} row(s) read so far.", run.CurrentStep, run.RowsRead); tone = ExplainTone.Info;
                return new(head, tone, pts);
        }

        // Compared with this pipeline's usual runs.
        if (past.Count >= 3 && dur is { } d && run.Status == RunStatus.Succeeded)
        {
            var medDur = Median(past.Select(r => r.Duration!.Value.TotalSeconds));
            var medRows = Median(past.Select(r => (double)r.RowsRead));
            var ratio = medDur > 0 ? d.TotalSeconds / medDur : 1;
            var rowRatio = medRows > 0 ? run.RowsRead / medRows : 1;
            var usual = TimeSpan.FromSeconds(medDur);
            if (ratio >= 2 && d.TotalSeconds >= 30)
                pts.Add(rowRatio >= 1.5
                    ? P(ExplainTone.Warn, "It took {0:0.#}× longer than usual (usually {1}) because it read {2:0.#}× more rows than usual ({3:N0}).", ratio, usual, rowRatio, medRows)
                    : P(ExplainTone.Warn, "It took {0:0.#}× longer than usual (usually {1}) with a similar number of rows, so the source or destination was slower than normal: check the load on those servers at that time.", ratio, usual));
            else if (ratio <= 0.5 && medDur >= 30)
                pts.Add(P(ExplainTone.Info, "It was {0:0.#}× faster than usual (usually {1}).", 1 / ratio, usual));
            if (medRows >= 10 && run.RowsRead == 0)
                pts.Add(P(ExplainTone.Warn, "It read no rows, while it usually reads about {0:N0}. Either nothing changed in the source, or the source was empty or not refreshed yet.", medRows));
            else if (medRows >= 100 && rowRatio <= 0.3)
                pts.Add(P(ExplainTone.Warn, "It read only {0:N0} rows, far fewer than the usual {1:N0}. Check that the source was fully refreshed before this run.", run.RowsRead, medRows));
            else if (rowRatio >= 3 && medRows >= 100)
                pts.Add(P(ExplainTone.Info, "It read {0:0.#}× more rows than usual ({1:N0}): a larger batch arrived, or the source was reloaded.", rowRatio, medRows));
        }
        else if (past.Count < 3 && run.Status == RunStatus.Succeeded)
            pts.Add(P(ExplainTone.Info, "Too few earlier runs to compare with yet; from the third successful run, this compares time and rows with the usual."));

        if (run.RowsRejected > 0)
        {
            var top = log.Select(l => RejectLine.Match(l.Message)).Where(m => m.Success).GroupBy(m => m.Groups["col"].Value.Trim()).OrderByDescending(g => g.Count()).FirstOrDefault();
            var share = run.RowsRead > 0 ? (double)run.RowsRejected / run.RowsRead : 0;
            var t = share > 0.05 ? ExplainTone.Warn : ExplainTone.Info;
            pts.Add(top is null
                ? P(t, "{0:N0} row(s) ({1:P1}) were rejected and not loaded. The rejected rows are in the run's log and quarantine file.", run.RowsRejected, share)
                : P(t, "{0:N0} row(s) ({1:P1}) were rejected and not loaded, mostly because of column {2}. The rejected rows are in the run's log and quarantine file.", run.RowsRejected, share, top.Key));
        }
        if (run.Drift.Count > 0)
            pts.Add(P(run.Drift.Any(x => x.Breaking) ? ExplainTone.Bad : ExplainTone.Info, "The source changed shape: {0}.", string.Join("; ", run.Drift.Take(4).Select(x => x.ToString()))));
        if (run.QualityScore is { } q && q < 100)
            pts.Add(P(q < 90 ? ExplainTone.Warn : ExplainTone.Info, "Quality score {0:0.#}%: {1} rule(s) did not fully pass.", q, run.Quality.Count(x => !x.Passed)));
        if (run.StartedAt is { } st && st - run.QueuedAt > TimeSpan.FromMinutes(5))
            pts.Add(P(ExplainTone.Warn, "It waited {0} in the queue before an agent picked it up: agents were busy or offline. Add an agent or raise its parallel runs.", st - run.QueuedAt));
        if (run.Attempt > 1) pts.Add(P(ExplainTone.Info, "This was attempt {0} of {1}; earlier attempts failed and were retried automatically.", run.Attempt, run.MaxAttempts));
        else if (run.Status == RunStatus.Failed && run.MaxAttempts > run.Attempt) pts.Add(P(ExplainTone.Info, "An automatic retry follows (attempt {0} of {1}).", run.Attempt + 1, run.MaxAttempts));
        if (run.WatermarkColumn is { Length: > 0 } wm) pts.Add(P(ExplainTone.Info, "Incremental load: only rows changed since the last successful run (by {0}).", wm));
        if (run.AgentName.Length > 0) pts.Add(run.RequestedBy.Length > 0
            ? P(ExplainTone.Info, "Ran on agent {0}, started by {1} ({2}).", run.AgentName, run.Trigger, run.RequestedBy)
            : P(ExplainTone.Info, "Ran on agent {0}, started by {1}.", run.AgentName, run.Trigger));
        return new(head, tone, pts);
    }

    /// <summary>The explanation as plain English text (for e-mails).</summary>
    public static string ToText(RunExplanation e) => e.Headline + "\n" + string.Join("\n", e.Points.Select(p => "  • " + p.Text));

    /// <summary>Fills a template; durations are written with <paramref name="time"/> (so each language can word them).</summary>
    public static string Fill(string format, IReadOnlyList<object?> args, Func<TimeSpan?, string> time, CultureInfo? culture = null) =>
        args.Count == 0 ? string.Format(culture ?? CultureInfo.InvariantCulture, format) :
        string.Format(culture ?? CultureInfo.InvariantCulture, format, args.Select(a => a is TimeSpan t ? time(t) : a).ToArray());

    private static string Escape(string s) => s.Replace("{", "{{").Replace("}", "}}");

    private static double Median(IEnumerable<double> xs) { var a = xs.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2; }

    public static string Time(TimeSpan? t)
    {
        if (t is not { } v) return "an unknown time";
        if (v.TotalSeconds < 60) return $"{Math.Max(0, v.TotalSeconds):0} s";
        if (v.TotalMinutes < 60) return $"{(int)v.TotalMinutes} min {v.Seconds} s";
        return $"{(int)v.TotalHours} h {v.Minutes} min";
    }

    private static string First(string error) { var l = error.Split('\n')[0].Trim(); return l.Length > 300 ? l[..300] + "…" : l; }
}
