using System.Security.Cryptography;
using DataEngineering.Domain;

namespace DataEngineering.Application.GenAi;

/// <summary>
/// Knowledge banks: documents split into passages, found by keyword search (and by meaning when the model connection has an
/// embedding model), answered by the model only from the retrieved passages with numbered citations. When no passage matches,
/// the question is not sent to the model at all. Uncited sentences and numbers that are not in the cited passages are flagged.
/// </summary>
public sealed class KnowledgeService(IKnowledgeRepository repo, Platform.ProjectService projects, ISettingsStore settings, ISecretProtector secrets,
    ILlmChat chat, ILlmEmbeddings embeddings, AccessGuard guard, AuditWriter audit)
{
    public const int MaxChunksPerBank = 5000, TopK = 6, EmbedBatch = 32;

    public async Task<IReadOnlyList<KnowledgeBank>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(b => scope.Sees(b.ProjectId)).ToList();
    }

    public async Task<KnowledgeBank> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var b = await repo.GetAsync(id, ct);
        if (b is null || !(await projects.ScopeAsync(ct)).CanOpen(b.ProjectId)) throw new NotFoundException("The knowledge bank no longer exists.");
        return b;
    }

    public async Task<KnowledgeBank> SaveAsync(KnowledgeBank input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        input.Description = Text.Clean(input.Description);
        if (input.Name.Length is 0 or > 100) throw new ValidationException("Give the knowledge bank a name (up to 100 characters).");
        var s = await settings.GetAsync(ct);
        if (input.ProfileId is { } pid && !s.LlmProfiles.Any(p => p.Id == pid)) throw new ValidationException("The chosen model connection no longer exists.");
        var existing = await repo.GetAsync(input.Id, ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        if ((await repo.ListAsync(ct)).Any(b => b.Id != input.Id && b.ProjectId == input.ProjectId && string.Equals(b.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A knowledge bank named '{input.Name}' already exists here.");
        var bank = existing ?? new KnowledgeBank { Id = input.Id, CreatedBy = user.UserName, ProjectId = input.ProjectId };
        bank.Name = input.Name; bank.Description = input.Description; bank.ProjectId = input.ProjectId;
        var profileChanged = existing is not null && existing.ProfileId != input.ProfileId;
        bank.ProfileId = input.ProfileId;
        await repo.SaveAsync(bank, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "knowledge.create" : "knowledge.update", bank.Name, $"model {LlmEndpoints.Name(s, bank.ProfileId)}", ct: ct);
        if (profileChanged && bank.Documents.Count > 0) await ReindexAsync(bank.Id, ct);
        return bank;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var b = await GetAsync(id, ct);
        await projects.RequireEditAsync(b.ProjectId, ct);
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "knowledge.delete", b.Name, $"{b.Documents.Count} document(s)", ct: ct);
    }

    /// <summary>Adds a document (a document with the same name is replaced): text is extracted, split into passages and, when possible, embedded.</summary>
    public async Task<KnowledgeDocument> AddDocumentAsync(Guid bankId, string fileName, byte[] bytes, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var bank = await GetAsync(bankId, ct);
        await projects.RequireEditAsync(bank.ProjectId, ct);
        var name = Path.GetFileName(fileName);
        var text = DocumentText.Extract(name, bytes);
        if (text.Trim().Length == 0) throw new ValidationException($"'{name}' has no text to search.");
        var pieces = Chunker.Split(text);
        var others = (await repo.ChunksAsync(bankId, ct)).Count(c => !string.Equals(c.Document, name, StringComparison.OrdinalIgnoreCase));
        if (others + pieces.Count > MaxChunksPerBank) throw new ValidationException($"A knowledge bank holds up to {MaxChunksPerBank:N0} passages; this document would bring it to {others + pieces.Count:N0}. Use another bank.");
        var old = bank.Documents.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
        var doc = new KnowledgeDocument { Id = old?.Id ?? Guid.NewGuid(), Name = name, Characters = text.Length, Chunks = pieces.Count, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), AddedBy = user.UserName };
        var chunks = pieces.Select((p, i) => new KnowledgeChunk { BankId = bankId, DocumentId = doc.Id, Document = name, Index = i, Text = p }).ToList();
        var note = await EmbedAsync(bank, chunks, ct);
        await repo.ReplaceChunksAsync(bankId, doc.Id, chunks, ct);
        bank.Documents.RemoveAll(d => d.Id == doc.Id);
        bank.Documents.Add(doc);
        await repo.SaveAsync(bank, ct);
        await audit.WriteAsync(user.UserName, "knowledge.add", bank.Name, $"{name}: {text.Length:N0} characters, {pieces.Count} passage(s){note}", ct: ct);
        return doc;
    }

    public async Task RemoveDocumentAsync(Guid bankId, Guid documentId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var bank = await GetAsync(bankId, ct);
        await projects.RequireEditAsync(bank.ProjectId, ct);
        var doc = bank.Documents.FirstOrDefault(d => d.Id == documentId) ?? throw new NotFoundException("The document is no longer in this bank.");
        await repo.ReplaceChunksAsync(bankId, documentId, [], ct);
        bank.Documents.Remove(doc);
        if (bank.Documents.Count == 0) bank.EmbeddedWith = "";
        await repo.SaveAsync(bank, ct);
        await audit.WriteAsync(user.UserName, "knowledge.remove", bank.Name, doc.Name, ct: ct);
    }

    /// <summary>Re-embeds every passage (after the model connection or its embedding model changed).</summary>
    public async Task ReindexAsync(Guid bankId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var bank = await GetAsync(bankId, ct);
        var chunks = (await repo.ChunksAsync(bankId, ct)).ToList();
        foreach (var c in chunks) c.Vector = null;
        bank.EmbeddedWith = "";
        var note = await EmbedAsync(bank, chunks, ct);
        await repo.ReplaceChunksAsync(bankId, null, chunks, ct);
        await repo.SaveAsync(bank, ct);
        await audit.WriteAsync(user.UserName, "knowledge.reindex", bank.Name, $"{chunks.Count} passage(s){note}", ct: ct);
    }

    /// <summary>Embeds passages when the bank's model connection has an embedding model; otherwise search stays keyword-only.</summary>
    private async Task<string> EmbedAsync(KnowledgeBank bank, List<KnowledgeChunk> chunks, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        LlmEndpoint endpoint;
        try { endpoint = LlmEndpoints.For(s, bank.ProfileId, secrets); }
        catch (ValidationException) { return "; keyword search only (no model connection)"; }
        if (string.IsNullOrWhiteSpace(endpoint.EmbeddingModel))
        {
            if (bank.EmbeddedWith.Length > 0) { bank.EmbeddedWith = ""; return "; keyword search only (the connection has no embedding model; older embeddings are no longer used)"; }
            return "; keyword search only";
        }
        if (bank.EmbeddedWith.Length > 0 && bank.EmbeddedWith != endpoint.EmbeddingModel)
            throw new ValidationException($"This bank was embedded with '{bank.EmbeddedWith}' but the connection now uses '{endpoint.EmbeddingModel}'. Re-index the bank first.");
        try
        {
            using (LlmPurpose.Begin($"knowledge index: {bank.Name}"))
                for (var i = 0; i < chunks.Count; i += EmbedBatch)
                {
                    var batch = chunks.Skip(i).Take(EmbedBatch).ToList();
                    var vectors = await embeddings.EmbedAsync(endpoint, batch.Select(c => c.Text).ToList(), ct);
                    for (var k = 0; k < batch.Count; k++) batch[k].Vector = vectors[k];
                }
            bank.EmbeddedWith = endpoint.EmbeddingModel;
            return $"; embedded with {endpoint.EmbeddingModel}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            foreach (var c in chunks) c.Vector = null;
            if (bank.EmbeddedWith.Length > 0) throw new ValidationException($"Embedding failed ({ex.Message}); the document was not added so the bank's search stays consistent.");
            return $"; keyword search only (embedding failed: {ex.Message})";
        }
    }

    public async Task<IReadOnlyList<RetrievalHit>> SearchAsync(Guid bankId, string query, CancellationToken ct = default)
    {
        var bank = await GetAsync(bankId, ct);
        return await SearchAsync(bank, query, ct);
    }

    private async Task<IReadOnlyList<RetrievalHit>> SearchAsync(KnowledgeBank bank, string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new ValidationException("Type a question.");
        var chunks = await repo.ChunksAsync(bank.Id, ct);
        float[]? qv = null;
        if (bank.EmbeddedWith.Length > 0)
        {
            var endpoint = LlmEndpoints.For(await settings.GetAsync(ct), bank.ProfileId, secrets);
            using (LlmPurpose.Begin($"knowledge search: {bank.Name}"))
                qv = (await embeddings.EmbedAsync(endpoint, [query.Trim()], ct))[0];
        }
        return Retriever.Search(chunks, query, qv, TopK);
    }

    /// <summary>Answers from the bank's passages only, with numbered citations; nothing is sent to the model when no passage matches.</summary>
    public async Task<GroundedAnswer> AskAsync(Guid bankId, string question, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var bank = await GetAsync(bankId, ct);
        if (bank.Documents.Count == 0) throw new ValidationException("Add documents to this knowledge bank first.");
        question = question.Trim();
        if (question.Length > 1000) throw new ValidationException("Keep the question under 1,000 characters.");
        var hits = await SearchAsync(bank, question, ct);
        if (hits.Count == 0)
        {
            await audit.WriteAsync(user.UserName, "knowledge.ask", bank.Name, "no matching passage; the model was not asked", ct: ct);
            return new("No passage in this knowledge bank matches the question, so it was not sent to the model. Try other words, or add the document that covers it.",
                false, [], [], [], [], ["No passage matched."]);
        }
        var endpoint = LlmEndpoints.For(await settings.GetAsync(ct), bank.ProfileId, secrets);
        string reply;
        using (LlmPurpose.Begin($"knowledge: {bank.Name}"))
            reply = await chat.CompleteAsync(endpoint, Grounding.System, Grounding.User(question, hits), ct);
        var answer = Grounding.Check(reply, hits);
        await audit.WriteAsync(user.UserName, "knowledge.ask", bank.Name,
            $"{hits.Count} passage(s); {(answer.Grounded ? $"cited {answer.Citations.Count}" : "not answered from sources")}{(answer.UncitedSentences.Count > 0 ? $"; {answer.UncitedSentences.Count} uncited sentence(s)" : "")}", ct: ct);
        return answer;
    }
}
