using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public sealed record ServingKeyIssued(ServingKey Key, string Secret);

/// <summary>One scored row: the value (regression) or the class, and class probabilities for classification.</summary>
public sealed record Prediction(object? Value, IReadOnlyDictionary<string, double>? Probabilities);

public sealed record PredictResponse(string Model, int Version, string Target, string Task, IReadOnlyList<Prediction> Predictions, IReadOnlyList<string> Warnings);

/// <summary>Production against the shadow version on the same served rows.</summary>
public sealed record ShadowReport(string ModelName, int Rows, int? ChampionVersion, int? ChallengerVersion, string Task,
    double? Agreement, double? MeanAbsoluteDifference, double? MeanDifference, DateTimeOffset? From, DateTimeOffset? To);

/// <summary>Why a serving call was refused, with the HTTP status the endpoint answers.</summary>
public sealed class ServingException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Real-time scoring of registered models over REST (POST /api/models/v1/{name}/predict): the version in Production
/// scores JSON rows with the same portable model pipelines use; keys are per model name and stored hashed; every call is
/// audited. A Staging version marked as shadow scores the same rows and is logged for comparison, never returned, and
/// never promoted by serving (promotion stays a person's decision or the retrain policy's).
/// </summary>
public sealed class ModelServingService(IqStore store, AccessGuard guard, AuditWriter audit)
{
    public const string Prefix = "dxmodel_";
    public const int MaxRows = 1000;
    public const int ShadowKeep = 5000;

    public async Task<IReadOnlyList<ServingKey>> KeysAsync(string modelName, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await store.ServingKeysAsync(ct)).Where(k => string.Equals(k.ModelName, modelName, StringComparison.OrdinalIgnoreCase)).OrderByDescending(k => k.CreatedAt).ToList();
    }

    /// <summary>Serving a model is a release, so it needs the Deploy permission. The secret is shown once.</summary>
    public async Task<ServingKeyIssued> IssueKeyAsync(string modelName, string label, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.DeployPipelines, ct);
        var name = (await store.ModelsAsync(ct)).FirstOrDefault(m => string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase))?.Name
                   ?? throw new NotFoundException($"No registered model is named '{modelName}'.");
        var secret = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var key = new ServingKey { ModelName = name, Name = string.IsNullOrWhiteSpace(label) ? "Serving key" : label.Trim(), KeyHash = Hash(secret), Hint = secret[^4..], CreatedBy = user.UserName };
        await store.UpdateServingKeysAsync(all => { all.Add(key); return 0; }, ct);
        await audit.WriteAsync(user.UserName, "model.serving-key.create", name, key.Name, ct: ct);
        return new(key, secret);
    }

    public async Task RevokeKeyAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.DeployPipelines, ct);
        var k = await store.UpdateServingKeysAsync(all => { var k = all.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("The key no longer exists."); k.Revoked = true; return k; }, ct);
        await audit.WriteAsync(user.UserName, "model.serving-key.revoke", k.ModelName, k.Name, ct: ct);
    }

    /// <summary>Marks a Staging version as the shadow of its name (one at a time), or clears it.</summary>
    public async Task SetShadowAsync(Guid modelId, bool on, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.DeployPipelines, ct);
        var label = await store.UpdateModelsAsync(all =>
        {
            var m = all.FirstOrDefault(x => x.Id == modelId) ?? throw new NotFoundException("The model no longer exists.");
            if (on && m.Stage != ModelStage.Staging) throw new ValidationException("Only a Staging version can run in shadow next to the version in Production.");
            if (on) foreach (var o in all.Where(x => x.Name == m.Name && x.Id != m.Id)) o.Shadow = false;
            m.Shadow = on;
            return $"{m.Name} v{m.Version}";
        }, ct);
        await audit.WriteAsync(user.UserName, on ? "model.shadow.on" : "model.shadow.off", label, ct: ct);
    }

    /// <summary>Scores the request rows. Throws <see cref="ServingException"/> with the status to answer.</summary>
    public async Task<PredictResponse> PredictAsync(string modelName, string? bearer, JsonElement body, CancellationToken ct = default)
    {
        if (bearer is null || !bearer.StartsWith(Prefix, StringComparison.Ordinal)) throw new ServingException(401, "invalid or missing key");
        var hash = Encoding.ASCII.GetBytes(Hash(bearer));
        var key = (await store.ServingKeysAsync(ct)).FirstOrDefault(k => !k.Revoked && string.Equals(k.ModelName, modelName, StringComparison.OrdinalIgnoreCase)
                                                                         && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(k.KeyHash), hash))
                  ?? throw new ServingException(401, "invalid or missing key");
        var models = (await store.ModelsAsync(ct)).Where(m => string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase)).ToList();
        var champion = models.FirstOrDefault(m => m.Stage == ModelStage.Production) ?? throw new ServingException(409, $"'{modelName}' has no version in Production.");
        if (champion.Scoring is not { } sm) throw new ServingException(409, $"{champion.Name} v{champion.Version} has no portable model to serve; register it again.");
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
            throw new ServingException(400, "the body must be {\"rows\": [ {\"column\": value, …}, … ]}");
        var count = rowsEl.GetArrayLength();
        if (count == 0) throw new ServingException(400, "no rows");
        if (count > MaxRows) throw new ServingException(413, $"at most {MaxRows} rows per request");

        var rows = new List<Dictionary<string, object?>>(count);
        foreach (var r in rowsEl.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) throw new ServingException(400, "each row must be a JSON object");
            var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in r.EnumerateObject()) d[p.Name] = Value(p.Value);
            rows.Add(d);
        }
        var inputs = sm.Features.Select(f => f.Input).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var warnings = inputs.Select(i => (i, n: rows.Count(r => !r.ContainsKey(i))))
            .Where(x => x.n > 0).Select(x => $"'{x.i}' is missing in {x.n} of {rows.Count} row(s); the model used its training average or no category for it.").ToList();
        var unknown = rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Where(k => !inputs.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0) warnings.Add($"Ignored field(s) the model does not use: {string.Join(", ", unknown.Take(10))}.");

        var predictions = new List<Prediction>(rows.Count);
        var raw = new List<double[]>(rows.Count);
        foreach (var r in rows)
        {
            var p = sm.Predict(sm.Encode(c => r.GetValueOrDefault(c)));
            raw.Add(p);
            predictions.Add(Shape(sm, p));
        }

        // Shadow: the challenger scores the same rows; only the comparison is kept.
        if (models.FirstOrDefault(m => m.Shadow && m.Stage == ModelStage.Staging) is { Scoring: { } ch } challenger)
        {
            var records = new List<ShadowRecord>(rows.Count);
            for (var i = 0; i < rows.Count; i++)
            {
                var q = ch.Predict(ch.Encode(c => rows[i].GetValueOrDefault(c)));
                records.Add(new ShadowRecord
                {
                    ModelName = champion.Name, ChampionVersion = champion.Version, ChallengerVersion = challenger.Version,
                    Champion = ScoringModel.Headline(sm.Task, raw[i]), Challenger = ScoringModel.Headline(ch.Task, q),
                    ChampionClass = TopClass(sm, raw[i]), ChallengerClass = TopClass(ch, q),
                });
            }
            await store.AppendShadowAsync(records, ShadowKeep, ct);
        }

        await store.UpdateServingKeysAsync(all => { if (all.FirstOrDefault(k => k.Id == key.Id) is { } k) { k.LastUsedAt = DateTimeOffset.UtcNow; k.Requests++; k.Rows += rows.Count; } return 0; }, ct);
        await audit.WriteAsync($"serving key '{key.Name}'", "model.predict", $"{champion.Name} v{champion.Version}", $"{rows.Count} row(s)", ct: ct);
        return new(champion.Name, champion.Version, sm.Target, sm.Task.ToString(), predictions, warnings);
    }

    /// <summary>How the shadow version agreed with Production on the rows served since it was turned on.</summary>
    public async Task<ShadowReport> ShadowReportAsync(string modelName, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var models = (await store.ModelsAsync(ct)).Where(m => string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase)).ToList();
        var champ = models.FirstOrDefault(m => m.Stage == ModelStage.Production);
        var shadow = models.FirstOrDefault(m => m.Shadow);
        var recs = (await store.ShadowAsync(ct)).Where(r => string.Equals(r.ModelName, modelName, StringComparison.OrdinalIgnoreCase)
                                                            && (champ is null || r.ChampionVersion == champ.Version) && (shadow is null || r.ChallengerVersion == shadow.Version)).ToList();
        var task = (champ ?? models.FirstOrDefault())?.Task.ToString() ?? "";
        if (recs.Count == 0) return new(modelName, 0, champ?.Version, shadow?.Version, task, null, null, null, null, null);
        double? agreement = recs.All(r => r.ChampionClass is not null && r.ChallengerClass is not null) ? recs.Count(r => r.ChampionClass == r.ChallengerClass) / (double)recs.Count : null;
        return new(modelName, recs.Count, recs[0].ChampionVersion, recs[0].ChallengerVersion, task, agreement,
            recs.Average(r => Math.Abs(r.Challenger - r.Champion)), recs.Average(r => r.Challenger - r.Champion), recs.Min(r => r.At), recs.Max(r => r.At));
    }

    private static Prediction Shape(ScoringModel m, double[] p)
    {
        if (m.Task == ScoreTask.Regression) return new(Math.Round(p[0], 6), null);
        var probs = new Dictionary<string, double>();
        for (var i = 0; i < p.Length && i < m.Classes.Count; i++) probs[m.Classes[i]] = Math.Round(p[i], 6);
        return new(TopClass(m, p), probs);
    }

    private static string? TopClass(ScoringModel m, double[] p) =>
        m.Task == ScoreTask.Regression || m.Classes.Count == 0 ? null : m.Classes[Array.IndexOf(p, p.Max())];

    private static object? Value(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDouble(),
        JsonValueKind.String => v.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => v.GetRawText(),
    };

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
