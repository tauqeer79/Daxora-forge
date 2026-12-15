using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Rest;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Streaming;

/// <summary>
/// Apache Kafka topics, and Azure Event Hubs through its Kafka endpoint, read as bounded batches: a run reads every
/// message up to the end of each partition as it was when the run started, then stops. Read-only: nothing is committed
/// to the broker. With change tracking and "keep every change", the position reached (an offset per partition) is
/// stored as the pipeline's watermark only after the destination committed, so each message is loaded once per run
/// history; a failed run reads the same messages again. Message values are JSON objects (nested fields become dotted
/// columns, as for REST sources) or plain text.
/// </summary>
public sealed class KafkaConnector : IConnector, ISourceConnector
{
    public const string Key = "kafka";
    public const string PositionPrefix = "kafka:";
    public const string KeyColumn = "kafka_key", PartitionColumn = "kafka_partition", OffsetColumn = "kafka_offset", TimestampColumn = "kafka_timestamp", TextColumn = "value";
    private const string None = "None", Plain = "SASL PLAIN over TLS", Scram256 = "SASL SCRAM-SHA-256 over TLS", Scram512 = "SASL SCRAM-SHA-512 over TLS";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Kafka / Event Hubs", "Streaming", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.Cdc | ConnectorCapabilities.ChangeHistory,
        [
            new("bootstrap", "Bootstrap servers", FieldKind.Text, Required: true, Placeholder: "broker1:9092,broker2:9092",
                Help: "Azure Event Hubs: <namespace>.servicebus.windows.net:9093 with SASL PLAIN, user $ConnectionString and the connection string as password."),
            new("security", "Security", FieldKind.Choice, Default: None, Choices: [None, Plain, Scram256, Scram512]),
            new("username", "User name", FieldKind.Text, VisibleWhen: "security=" + Plain + "|" + Scram256 + "|" + Scram512),
            new("password", "Password", FieldKind.Secret, VisibleWhen: "security=" + Plain + "|" + Scram256 + "|" + Scram512),
            new("format", "Message values", FieldKind.Choice, Default: "JSON", Choices: ["JSON", "Text"],
                Help: "JSON: each message is an object and its fields become columns. Text: the whole value is one column."),
        ],
        [],
        "Topics read as bounded batches; with change tracking each run reads only new messages.");

    internal static ClientConfig Config(ConnectorContext c)
    {
        var cfg = new ClientConfig { BootstrapServers = c.Get("bootstrap"), SocketTimeoutMs = (int)Math.Clamp(c.Timeout.TotalMilliseconds, 5_000, 300_000) };
        var sec = c.Get("security", None);
        if (sec != None)
        {
            cfg.SecurityProtocol = SecurityProtocol.SaslSsl;
            cfg.SaslMechanism = sec == Plain ? SaslMechanism.Plain : sec == Scram256 ? SaslMechanism.ScramSha256 : SaslMechanism.ScramSha512;
            cfg.SaslUsername = c.Get("username");
            cfg.SaslPassword = c.Secret ?? "";
        }
        if (cfg.BootstrapServers.Length == 0) throw new InvalidOperationException("Enter the bootstrap servers.");
        return cfg;
    }

    private static Metadata Metadata(ConnectorContext c)
    {
        using var admin = new AdminClientBuilder(Config(c)).Build();
        return admin.GetMetadata(TimeSpan.FromSeconds(Math.Clamp(c.Timeout.TotalSeconds, 5, 120)));
    }

    public Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct) => Task.Run(() =>
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var md = Metadata(context);
            var topics = md.Topics.Count(t => !t.Topic.StartsWith("__", StringComparison.Ordinal) && t.Error.Code == ErrorCode.NoError);
            return new ConnectionTestResult(true, $"Connected to {md.Brokers.Count} broker(s); {topics} topic(s) visible.", null, sw.Elapsed);
        }
        catch (KafkaException ex) { return new ConnectionTestResult(false, $"Kafka: {ex.Error.Reason}", null, sw.Elapsed); }
    }, ct);

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct) => Task.Run(() =>
    {
        var md = Metadata(context);
        using var consumer = Consumer(context);
        var list = new List<CatalogObject>();
        foreach (var t in md.Topics.Where(t => !t.Topic.StartsWith("__", StringComparison.Ordinal) && t.Error.Code == ErrorCode.NoError).OrderBy(t => t.Topic))
        {
            ct.ThrowIfCancellationRequested();
            long? messages = 0;
            foreach (var p in t.Partitions)
            {
                try { var w = consumer.QueryWatermarkOffsets(new TopicPartition(t.Topic, p.PartitionId), TimeSpan.FromSeconds(10)); messages += w.High.Value - w.Low.Value; }
                catch (KafkaException) { messages = null; break; }
            }
            list.Add(new CatalogObject(t.Topic, t.Topic, "Topic", null, messages, null));
        }
        return new DiscoveryResult(list, false, "Message counts are the retained offsets per topic (what a full read would see).");
    }, ct);

    private static IConsumer<byte[]?, byte[]?> Consumer(ConnectorContext c) =>
        new ConsumerBuilder<byte[]?, byte[]?>(new ConsumerConfig(Config(c))
        {
            // Partitions are assigned by hand and nothing is committed: positions live in Daxora ETL's watermark.
            GroupId = "daxora-etl-reader",
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            EnablePartitionEof = true,
            AutoOffsetReset = AutoOffsetReset.Earliest,
        }).Build();

    /// <summary>"kafka:0=12,1=40" → partition → next offset to read.</summary>
    public static Dictionary<int, long> ParsePosition(string? text)
    {
        var map = new Dictionary<int, long>();
        if (string.IsNullOrWhiteSpace(text)) return map;
        if (!text.StartsWith(PositionPrefix, StringComparison.Ordinal)) throw new InvalidDataException($"The stored position '{text}' is not a Kafka position; reset the watermark to read the topic from the start.");
        foreach (var part in text[PositionPrefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=');
            if (kv.Length != 2 || !int.TryParse(kv[0], CultureInfo.InvariantCulture, out var p) || !long.TryParse(kv[1], CultureInfo.InvariantCulture, out var o))
                throw new InvalidDataException($"The stored position '{text}' is not valid.");
            map[p] = o;
        }
        return map;
    }

    public static string FormatPosition(IReadOnlyDictionary<int, long> next) =>
        PositionPrefix + string.Join(",", next.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("Kafka topics do not accept SQL queries.");
        if (options.ChangeTracking && !options.ChangeHistory)
            throw new NotSupportedException("A Kafka topic is an event log, not a table with keys: turn on \"Keep every change\" so each message is appended as a row.");
        return await Task.Run(() => KafkaRowReader.Open(context, objectPath, options, Consumer(context), () => Consumer(context), ct), ct);
    }
}

internal sealed class KafkaRowReader : IChangeReader, IChangeDescription
{
    private readonly IConsumer<byte[]?, byte[]?> _consumer;
    private readonly string _topic;
    private readonly Dictionary<int, long> _start, _end;
    private readonly HashSet<int> _done;
    private readonly List<ConsumeResult<byte[]?, byte[]?>> _sample = [];
    private readonly bool _text, _history;
    private readonly long? _maxRows;
    private readonly TimeSpan _idle;
    private Dictionary<string, int> _index = [];
    /// <summary>Columns before this position come from the message value; the rest are Kafka's own (key, partition, offset…).</summary>
    private int _fields;

    private KafkaRowReader(IConsumer<byte[]?, byte[]?> consumer, string topic, Dictionary<int, long> start, Dictionary<int, long> end, bool text, bool history, long? maxRows, TimeSpan idle, bool initial)
    {
        _consumer = consumer; _topic = topic; _start = start; _end = end; _text = text; _history = history; _maxRows = maxRows; _idle = idle;
        _done = end.Where(e => start[e.Key] >= e.Value).Select(e => e.Key).ToHashSet();
        IsInitialLoad = initial;
    }

    public IReadOnlyList<SourceColumn> Columns { get; private set; } = [];
    public bool FilterPushedDown => false;
    public bool IsInitialLoad { get; }
    public IReadOnlyList<string> KeyColumns => [];
    public long SyncVersion => _end.Values.Sum();
    public string SyncPosition => KafkaConnector.FormatPosition(_end);
    public long Pending => _end.Sum(e => e.Value - _start[e.Key]);
    public string Describe => $"Kafka topic {_topic}: {Pending:N0} message(s) to read across {_end.Count} partition(s) "
                              + $"({string.Join(", ", _end.Keys.Order().Select(p => $"{p}: {_start[p]}→{_end[p]}"))}); the position is stored after the destination commits.";

    internal static KafkaRowReader Open(ConnectorContext c, string topic, ReadOptions o, IConsumer<byte[]?, byte[]?> consumer, Func<IConsumer<byte[]?, byte[]?>> peekConsumer, CancellationToken ct)
    {
        try
        {
            var wait = TimeSpan.FromSeconds(Math.Clamp(c.Timeout.TotalSeconds, 5, 120));
            Metadata md;
            using (var admin = new AdminClientBuilder(KafkaConnector.Config(c)).Build()) md = admin.GetMetadata(topic, wait);
            var t = md.Topics.SingleOrDefault(x => x.Topic == topic);
            if (t is null || t.Error.Code != ErrorCode.NoError || t.Partitions.Count == 0) throw new InvalidOperationException($"Topic '{topic}' was not found on the broker.");
            var stored = o.ChangeTracking ? KafkaConnector.ParsePosition(o.ChangesSinceText) : [];
            var start = new Dictionary<int, long>(); var end = new Dictionary<int, long>(); var low = new Dictionary<int, long>();
            foreach (var p in t.Partitions.Select(p => p.PartitionId).Order())
            {
                var w = consumer.QueryWatermarkOffsets(new TopicPartition(topic, p), wait);
                var from = stored.TryGetValue(p, out var s) ? s : w.Low.Value;
                if (from < w.Low.Value)
                    throw new InvalidDataException($"Partition {p} of '{topic}' no longer holds offsets {from} to {w.Low.Value - 1}: the topic's retention deleted them before this pipeline read them. "
                                                   + "Reset the watermark to load what remains, and consider running the pipeline more often.");
                start[p] = from; end[p] = Math.Max(from, w.High.Value); low[p] = w.Low.Value;
            }
            var text = c.Get("format", "JSON") == "Text";
            var history = o.ChangeTracking && o.ChangeHistory;
            var reader = new KafkaRowReader(consumer, topic, start, end, text, history, o.MaxRows, wait, stored.Count == 0);
            consumer.Assign(start.Where(x => x.Value < end[x.Key]).Select(x => new TopicPartitionOffset(topic, x.Key, x.Value)).ToList());
            // Sample the first messages for the columns; they are replayed by ReadAsync, not read twice.
            var target = (int)Math.Min(RestConnector.SchemaSampleRecords, o.MaxRows ?? long.MaxValue);
            if (target > 0) foreach (var m in reader.Consume(ct)) { reader._sample.Add(m); if (reader._sample.Count >= target) break; }
            // The columns come from the messages about to be read plus the latest retained ones, so a batch with few or no
            // new messages still reports the topic's usual fields.
            var schemaSample = reader._sample.ToList();
            if (!text && target > 0 && schemaSample.Count < target) schemaSample.AddRange(Tail(peekConsumer, topic, low, end, target - schemaSample.Count, wait, ct));
            IReadOnlyList<SourceColumn> fields = text ? [new(KafkaConnector.TextColumn, ColumnType.Text(), true, "string", false)]
                : RestConnector.InferColumns(schemaSample.Select(m => Json(m, topic)).Where(e => e.ValueKind == JsonValueKind.Object).ToList());
            var meta = new List<SourceColumn>
            {
                new(KafkaConnector.KeyColumn, ColumnType.Text(), true, "bytes", true),
                new(KafkaConnector.PartitionColumn, new(CanonicalType.Int32), false, "int32", true),
                new(KafkaConnector.OffsetColumn, new(CanonicalType.Int64), false, "int64", true),
                new(KafkaConnector.TimestampColumn, new(CanonicalType.DateTime), true, "timestamp", true),
            };
            var own = fields.Where(f => meta.All(m => m.Name != f.Name)).ToList();
            var cols = own.Concat(meta).ToList();
            reader._fields = own.Count;
            if (history)
                cols.AddRange([
                    new(ChangeTrackingInfo.SourceOperation, ColumnType.Text(1), false, "char", true),
                    new(ChangeTrackingInfo.SourceTime, new(CanonicalType.DateTime), true, "timestamp", true),
                    new(ChangeTrackingInfo.SourceSequence, ColumnType.Text(50), false, "text", true)]);
            reader.Columns = cols;
            reader._index = cols.Select((x, i) => (x.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
            return reader;
        }
        catch
        {
            consumer.Close(); consumer.Dispose();
            throw;
        }
    }

    /// <summary>Up to <paramref name="count"/> of the latest retained messages, read with a separate consumer (only for the columns).</summary>
    private static List<ConsumeResult<byte[]?, byte[]?>> Tail(Func<IConsumer<byte[]?, byte[]?>> make, string topic, Dictionary<int, long> low, Dictionary<int, long> end, int count, TimeSpan wait, CancellationToken ct)
    {
        var list = new List<ConsumeResult<byte[]?, byte[]?>>();
        var per = Math.Max(1, count / Math.Max(1, end.Count));
        var from = end.Where(e => e.Value > low[e.Key]).ToDictionary(e => e.Key, e => Math.Max(low[e.Key], e.Value - per));
        if (from.Count == 0) return list;
        using var peek = make();
        try
        {
            peek.Assign(from.Select(x => new TopicPartitionOffset(topic, x.Key, x.Value)).ToList());
            var open = from.Keys.ToHashSet();
            var sw = Stopwatch.StartNew();
            while (open.Count > 0 && sw.Elapsed < wait)
            {
                ct.ThrowIfCancellationRequested();
                var m = peek.Consume(TimeSpan.FromMilliseconds(500));
                if (m is null) continue;
                var p = m.Partition.Value;
                if (m.IsPartitionEOF || m.Offset.Value >= end[p]) { open.Remove(p); continue; }
                list.Add(m);
                if (m.Offset.Value + 1 >= end[p]) open.Remove(p);
            }
        }
        finally { try { peek.Close(); } catch (KafkaException) { } }
        return list;
    }

    private static JsonElement Json(ConsumeResult<byte[]?, byte[]?> m, string topic)
    {
        if (m.Message.Value is null) return default;   // a tombstone: key only
        try { return JsonDocument.Parse(m.Message.Value).RootElement.Clone(); }
        catch (JsonException ex) { throw new InvalidDataException($"Message at partition {m.Partition.Value}, offset {m.Offset.Value} of '{topic}' is not JSON ({ex.Message}). Choose 'Text' message values to read it as text."); }
    }

    private void Finish(int partition)
    {
        if (_done.Add(partition)) _consumer.IncrementalUnassign([new TopicPartition(_topic, partition)]);
    }

    /// <summary>Messages from the start positions up to (not including) the end positions captured when the reader opened.</summary>
    private IEnumerable<ConsumeResult<byte[]?, byte[]?>> Consume(CancellationToken ct)
    {
        var idleSince = Stopwatch.StartNew();
        while (_done.Count < _end.Count)
        {
            ct.ThrowIfCancellationRequested();
            var m = _consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (m is null)
            {
                if (idleSince.Elapsed > _idle) throw new TimeoutException($"No message arrived from '{_topic}' for {_idle.TotalSeconds:0} s although partitions {string.Join(", ", _end.Keys.Except(_done))} have unread messages.");
                continue;
            }
            idleSince.Restart();
            var p = m.Partition.Value;
            if (_done.Contains(p)) continue;
            if (m.IsPartitionEOF || m.Offset.Value >= _end[p]) { Finish(p); continue; }
            if (m.Offset.Value + 1 >= _end[p]) Finish(p);
            yield return m;
        }
    }

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        long n = 0;
        var flat = new Dictionary<string, JsonElement>();
        object?[] Row(ConsumeResult<byte[]?, byte[]?> m)
        {
            var values = new object?[Columns.Count];
            if (_text) values[_index[KafkaConnector.TextColumn]] = m.Message.Value is null ? null : Encoding.UTF8.GetString(m.Message.Value);
            else if (Json(m, _topic) is { ValueKind: JsonValueKind.Object } e)
            {
                flat.Clear();
                RestConnector.Flatten(e, "", flat);
                foreach (var (k, v) in flat) if (_index.TryGetValue(k, out var i) && i < _fields) values[i] = RestConnector.Value(v, Columns[i]);
            }
            DateTime? at = m.Message.Timestamp.Type == TimestampType.NotAvailable ? null : m.Message.Timestamp.UtcDateTime;
            values[_index[KafkaConnector.KeyColumn]] = m.Message.Key is null ? null : Encoding.UTF8.GetString(m.Message.Key);
            values[_index[KafkaConnector.PartitionColumn]] = m.Partition.Value;
            values[_index[KafkaConnector.OffsetColumn]] = m.Offset.Value;
            values[_index[KafkaConnector.TimestampColumn]] = at;
            if (_history)
            {
                values[_index[ChangeTrackingInfo.SourceOperation]] = "I";
                values[_index[ChangeTrackingInfo.SourceTime]] = at;
                values[_index[ChangeTrackingInfo.SourceSequence]] = $"{m.Partition.Value:D5}-{m.Offset.Value:D19}";
            }
            return values;
        }
        foreach (var m in _sample)
        {
            if (_maxRows is { } max && n++ >= max) yield break;
            yield return Row(m);
        }
        await Task.Yield();
        foreach (var m in Consume(ct))
        {
            if (_maxRows is { } max && n++ >= max) yield break;
            yield return Row(m);
        }
    }

    public ValueTask DisposeAsync()
    {
        try { _consumer.Close(); } catch (KafkaException) { }
        _consumer.Dispose();
        return ValueTask.CompletedTask;
    }
}
