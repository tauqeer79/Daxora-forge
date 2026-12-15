using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Collaboration;

public sealed record DiscussionThread(Comment First, IReadOnlyList<Comment> Replies)
{
    public bool Resolved => First.ResolvedAt is not null;
}

/// <summary>
/// Discussions on objects (pipelines, rolling aggregates, prompts, knowledge banks…): threads with replies, @mentions that land in
/// the mentioned person's inbox, and resolving a thread. Anyone who can open the object can read and write; only the author
/// edits a comment; the author or an administrator deletes it.
/// </summary>
public sealed class DiscussionService(ICommentRepository comments, IInboxRepository inbox, IUserRepository users, AccessGuard guard, AuditWriter audit)
{
    public const int MaxLength = 4000;
    private static readonly Regex MentionRx = new(@"(?<![\w@])@([A-Za-z0-9._\-]{2,64})");

    public async Task<IReadOnlyList<DiscussionThread>> ThreadsAsync(string objectType, string objectId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var all = (await comments.ListForAsync(objectType, objectId, ct)).OrderBy(c => c.CreatedAt).ToList();
        return all.Where(c => c.ThreadId is null).Select(f => new DiscussionThread(f, all.Where(r => r.ThreadId == f.Id).ToList()))
            .OrderBy(t => t.Resolved).ThenByDescending(t => t.Replies.Select(r => r.CreatedAt).Append(t.First.CreatedAt).Max()).ToList();
    }

    public async Task<int> OpenCountAsync(string objectType, string objectId, CancellationToken ct = default) =>
        (await comments.ListForAsync(objectType, objectId, ct)).Count(c => c.ThreadId is null && c.ResolvedAt is null);

    /// <summary>Starts a thread (threadId null) or replies. @user names that exist are notified; the link opens the object.</summary>
    public async Task<Comment> PostAsync(string objectType, string objectId, string objectName, Guid? projectId, Guid? threadId, string text, string link, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        text = text.Trim();
        if (text.Length == 0) throw new ValidationException("Write a comment.");
        if (text.Length > MaxLength) throw new ValidationException($"Keep comments under {MaxLength:N0} characters.");
        Comment? first = null;
        if (threadId is { } tid)
        {
            first = await comments.GetAsync(tid, ct);
            if (first is null || first.ObjectType != objectType || first.ObjectId != objectId) throw new NotFoundException("The discussion no longer exists.");
        }
        var known = (await users.ListAsync(ct)).Where(u => !u.IsDisabled).ToDictionary(u => u.UserName, StringComparer.OrdinalIgnoreCase);
        var mentions = MentionRx.Matches(text).Select(m => m.Groups[1].Value.TrimEnd('.', '-')).Where(known.ContainsKey).Select(n => known[n].UserName)
            .Where(n => !string.Equals(n, user.UserName, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var c = new Comment { ObjectType = objectType, ObjectId = objectId, ObjectName = Text.Clean(objectName), ProjectId = projectId, ThreadId = threadId, Author = user.UserName, Text = text, Mentions = mentions };
        await comments.SaveAsync(c, ct);
        if (first is not null && first.ResolvedAt is not null) { first.ResolvedAt = null; first.ResolvedBy = null; await comments.SaveAsync(first, ct); }
        var excerpt = text.Length > 160 ? text[..160] + "…" : text;
        foreach (var m in mentions)
            await inbox.SaveAsync(new InboxItem { UserName = m, Kind = "mention", From = user.UserName, Text = $"mentioned you on {c.ObjectName}: {excerpt}", Link = link }, ct);
        if (first is not null)
        {
            var participants = (await comments.ListForAsync(objectType, objectId, ct)).Where(x => x.Id == first.Id || x.ThreadId == first.Id).Select(x => x.Author)
                .Where(a => !string.Equals(a, user.UserName, StringComparison.OrdinalIgnoreCase) && !mentions.Contains(a, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var p in participants)
                await inbox.SaveAsync(new InboxItem { UserName = p, Kind = "reply", From = user.UserName, Text = $"replied on {c.ObjectName}: {excerpt}", Link = link }, ct);
        }
        await audit.WriteAsync(user.UserName, threadId is null ? "comment.start" : "comment.reply", $"{objectType}: {c.ObjectName}", mentions.Count == 0 ? "" : $"mentions {string.Join(", ", mentions)}", ct: ct);
        return c;
    }

    public async Task EditAsync(Guid id, string text, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var c = await comments.GetAsync(id, ct) ?? throw new NotFoundException("The comment no longer exists.");
        if (!string.Equals(c.Author, user.UserName, StringComparison.OrdinalIgnoreCase)) throw new AccessDeniedException("Only the author can edit a comment.");
        text = text.Trim();
        if (text.Length is 0 or > MaxLength) throw new ValidationException($"A comment is 1 to {MaxLength:N0} characters.");
        c.Text = text; c.EditedAt = DateTimeOffset.UtcNow;
        await comments.SaveAsync(c, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var c = await comments.GetAsync(id, ct) ?? throw new NotFoundException("The comment no longer exists.");
        if (!string.Equals(c.Author, user.UserName, StringComparison.OrdinalIgnoreCase) && user.Role != AppRole.Administrator)
            throw new AccessDeniedException("Only the author or an administrator can delete a comment.");
        foreach (var r in (await comments.ListForAsync(c.ObjectType, c.ObjectId, ct)).Where(r => r.ThreadId == c.Id)) await comments.DeleteAsync(r.Id, ct);
        await comments.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "comment.delete", $"{c.ObjectType}: {c.ObjectName}", $"by {c.Author}", ct: ct);
    }

    public async Task ResolveAsync(Guid threadId, bool resolved, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var c = await comments.GetAsync(threadId, ct) ?? throw new NotFoundException("The discussion no longer exists.");
        if (c.ThreadId is not null) throw new ValidationException("Resolve the discussion from its first comment.");
        c.ResolvedAt = resolved ? DateTimeOffset.UtcNow : null;
        c.ResolvedBy = resolved ? user.UserName : null;
        await comments.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, resolved ? "comment.resolve" : "comment.reopen", $"{c.ObjectType}: {c.ObjectName}", "", ct: ct);
    }

    // ------------------------------------------------------------------ inbox

    public async Task<IReadOnlyList<InboxItem>> InboxAsync(bool unreadOnly = false, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await inbox.ListForAsync(user.UserName, ct)).Where(i => !unreadOnly || i.ReadAt is null).OrderByDescending(i => i.CreatedAt).Take(200).ToList();
    }

    public async Task<int> UnreadAsync(CancellationToken ct = default)
    {
        var user = await guard.CurrentAsync(ct);
        return user is null ? 0 : (await inbox.ListForAsync(user.UserName, ct)).Count(i => i.ReadAt is null);
    }

    public async Task MarkReadAsync(Guid? id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        foreach (var i in (await inbox.ListForAsync(user.UserName, ct)).Where(i => i.ReadAt is null && (id is null || i.Id == id)))
        {
            i.ReadAt = DateTimeOffset.UtcNow;
            await inbox.SaveAsync(i, ct);
        }
    }
}
