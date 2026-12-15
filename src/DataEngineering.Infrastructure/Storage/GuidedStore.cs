using DataEngineering.Application;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Infrastructure.Storage;

public sealed class JsonGuidedDraftRepository(MetadataOptions options) : IGuidedDraftRepository
{
    private readonly JsonCollection<GuidedDraft> _store = new(Path.Combine(options.MetadataPath, "guided-drafts.json"), d => d.Id, options);
    public Task<IReadOnlyList<GuidedDraft>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<GuidedDraft?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(GuidedDraft draft, CancellationToken ct = default) => _store.UpsertAsync(draft, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonGuidedTermRepository(MetadataOptions options) : IGuidedTermRepository
{
    private readonly JsonCollection<GuidedTerm> _store = new(Path.Combine(options.MetadataPath, "guided-terms.json"), t => t.Id, options);
    public Task<IReadOnlyList<GuidedTerm>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task SaveAsync(GuidedTerm term, CancellationToken ct = default) => _store.UpsertAsync(term, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonFlowPrefsRepository(MetadataOptions options) : DataEngineering.Application.Governance.IFlowPrefsRepository
{
    private readonly JsonCollection<DataEngineering.Application.Governance.FlowPrefs> _store = new(Path.Combine(options.MetadataPath, "flow-prefs.json"), p => p.Id, options);
    public async Task<DataEngineering.Application.Governance.FlowPrefs?> GetAsync(Guid userId, string scope, CancellationToken ct = default) =>
        (await _store.ListAsync(ct)).FirstOrDefault(p => p.UserId == userId && p.Scope == scope);
    public Task SaveAsync(DataEngineering.Application.Governance.FlowPrefs prefs, CancellationToken ct = default) => _store.UpsertAsync(prefs, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}
