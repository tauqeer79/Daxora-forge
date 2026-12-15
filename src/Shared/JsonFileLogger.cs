using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Logging;

/// <summary>
/// Structured logs: one JSON object per line, in a daily file (Logging:File:Path), kept for Logging:File:RetainDays.
/// Built in so services (Windows services have no console) produce machine-readable logs without extra packages.
/// </summary>
public static class StructuredLogging
{
    /// <summary>Logging:Format = "json" switches the console to JSON; Logging:File:Path adds daily JSON-lines files.</summary>
    public static void AddStructuredLogging(this ILoggingBuilder logging, IConfiguration config, string contentRoot, string app)
    {
        if (string.Equals(config["Logging:Format"], "json", StringComparison.OrdinalIgnoreCase))
        {
            logging.ClearProviders();
            logging.AddJsonConsole(o => { o.IncludeScopes = true; o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ"; o.UseUtcTimestamp = true; });
        }
        var path = config["Logging:File:Path"];
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!Path.IsPathRooted(path)) path = Path.Combine(contentRoot, path);
            var retain = int.TryParse(config["Logging:File:RetainDays"], out var d) ? Math.Clamp(d, 1, 365) : 14;
            logging.Services.AddSingleton<ILoggerProvider>(new JsonFileLoggerProvider(path, app, retain));
        }
    }
}

public sealed class JsonFileLoggerProvider(string folder, string app, int retainDays) : ILoggerProvider
{
    private readonly ConcurrentDictionary<string, JsonFileLogger> _loggers = new();
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private DateOnly _day;

    public ILogger CreateLogger(string category) => _loggers.GetOrAdd(category, c => new JsonFileLogger(this, c));

    internal void Write(string category, LogLevel level, EventId id, string message, Exception? ex)
    {
        var now = DateTime.UtcNow;
        var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("ts", now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            w.WriteString("level", level.ToString());
            w.WriteString("app", app);
            w.WriteString("category", category);
            if (id.Id != 0) w.WriteNumber("eventId", id.Id);
            w.WriteString("message", message);
            if (ex is not null) { w.WriteString("exception", ex.GetType().FullName); w.WriteString("detail", ex.ToString()); }
            w.WriteEndObject();
        }
        var line = Encoding.UTF8.GetString(buffer.ToArray());
        lock (_gate)
        {
            try
            {
                var today = DateOnly.FromDateTime(now);
                if (_writer is null || today != _day)
                {
                    _writer?.Dispose();
                    Directory.CreateDirectory(folder);
                    _writer = new StreamWriter(new FileStream(Path.Combine(folder, $"{app}-{now:yyyyMMdd}.jsonl"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
                    _day = today;
                    foreach (var old in Directory.EnumerateFiles(folder, $"{app}-*.jsonl").Where(f => File.GetLastWriteTimeUtc(f) < now.AddDays(-retainDays)))
                        try { File.Delete(old); } catch { /* in use elsewhere */ }
                }
                _writer.WriteLine(line);
            }
            catch { /* logging must never break the app */ }
        }
    }

    public void Dispose() { lock (_gate) _writer?.Dispose(); }

    private sealed class JsonFileLogger(JsonFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level)) owner.Write(category, level, id, formatter(state, ex), ex);
        }
    }
}
