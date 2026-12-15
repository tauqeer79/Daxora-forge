using DataEngineering.Domain;

namespace DataEngineering.Application;

/// <summary>Base for errors the UI shows to the user as-is. Messages must never contain secrets.</summary>
public abstract class AppException(string message) : Exception(message);

public sealed class AccessDeniedException(string message) : AppException(message);

public sealed class NotFoundException(string message) : AppException(message);

public sealed class ValidationException(IReadOnlyList<string> errors) : AppException(string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
    public ValidationException(string error) : this([error]) { }
}

/// <summary>Loads the caller fresh from the user store on every check, so a disabled or demoted user loses access at once.</summary>
/// <summary>
/// Background work done on someone's behalf (a scheduled dashboard e-mail): inside <see cref="Use"/> the guard treats
/// that user as the caller, with their current role and projects. <c>maskSensitive</c> masks sensitive columns even for
/// people allowed to see them, because the output leaves the platform.
/// </summary>
public static class ActingUser
{
    private static readonly AsyncLocal<(Guid Id, bool Mask)?> Current = new();
    public static Guid? Id => Current.Value?.Id;
    public static bool MaskSensitive => Current.Value?.Mask == true;

    public static IDisposable Use(Guid userId, bool maskSensitive)
    {
        var previous = Current.Value;
        Current.Value = (userId, maskSensitive);
        return new Restore(() => Current.Value = previous);
    }

    private sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }
}

public sealed class AccessGuard(ICurrentUserAccessor accessor, IUserRepository users)
{
    public string CorrelationId => accessor.CorrelationId;

    public async Task<AppUser?> CurrentAsync(CancellationToken ct = default)
    {
        var id = ActingUser.Id ?? await accessor.GetUserIdAsync();
        if (id is null) return null;
        var user = await users.GetAsync(id.Value, ct);
        return user is null || user.IsDisabled ? null : user;
    }

    public async Task<AppUser> RequireAsync(Permission permission, CancellationToken ct = default)
    {
        var user = await CurrentAsync(ct) ?? throw new AccessDeniedException("Sign in with an active account to continue.");
        if (!RolePermissions.Has(user.Role, permission))
            throw new AccessDeniedException($"The {RolePermissions.Label(user.Role)} role does not allow this action ({permission}).");
        return user;
    }
}

public sealed class AuditWriter(IAuditLog log, ICurrentUserAccessor accessor)
{
    public Task WriteAsync(string actor, string action, string target, string details = "", bool success = true, CancellationToken ct = default) =>
        log.WriteAsync(new AuditEntry
        {
            Actor = actor,
            Action = action,
            Target = target,
            Details = details.Length > 2000 ? details[..2000] : details,
            Success = success,
            CorrelationId = accessor.CorrelationId
        }, ct);
}

public static class Text
{
    public static string Clean(string? value) => (value ?? "").Trim();

    public static IReadOnlyList<string> SplitList(string? value) =>
        (value ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
