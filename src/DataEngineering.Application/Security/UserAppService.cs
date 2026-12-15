using System.Net.Mail;
using DataEngineering.Domain;

namespace DataEngineering.Application.Security;

public sealed record UserView(Guid Id, string UserName, string DisplayName, string Email, AppRole Role,
    bool IsDisabled, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt, bool IsLockedOut, bool CanSeeSensitive = false);

public sealed class NewUserInput
{
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public AppRole Role { get; set; } = AppRole.Viewer;
    public string Password { get; set; } = "";
}

public enum LoginStatus { Success, InvalidCredentials, LockedOut, Disabled }

public sealed record LoginOutcome(LoginStatus Status, AppUser? User, string Message);

public static class PasswordPolicy
{
    public const int MinLength = 10;

    public static IEnumerable<string> Validate(string userName, string password)
    {
        if (password.Length < MinLength) yield return $"Password must be at least {MinLength} characters.";
        var classes = new[] { password.Any(char.IsUpper), password.Any(char.IsLower), password.Any(char.IsDigit), password.Any(c => !char.IsLetterOrDigit(c)) }.Count(x => x);
        if (classes < 3) yield return "Password must mix at least three of: upper case, lower case, digits, symbols.";
        if (userName.Length > 0 && password.Contains(userName, StringComparison.OrdinalIgnoreCase))
            yield return "Password must not contain the username.";
    }
}

/// <summary>Sign-in and first-run setup. These calls are anonymous by nature, so they carry their own guards.</summary>
public sealed class AuthService(IUserRepository users, IPasswordHasher hasher, AuditWriter audit, ISettingsStore settings)
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public async Task<bool> NeedsSetupAsync(CancellationToken ct = default) => (await users.ListAsync(ct)).Count == 0;

    public async Task<AppUser> CreateInitialAdministratorAsync(NewUserInput input, CancellationToken ct = default)
    {
        if (!await NeedsSetupAsync(ct))
            throw new AccessDeniedException("Setup has already been completed. Sign in instead.");
        input.Role = AppRole.Administrator;
        var user = UserFactory.Build(input, hasher, await users.ListAsync(ct));
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(user.UserName, "setup.administrator", user.UserName, "first administrator created", ct: ct);
        return user;
    }

    public async Task<LoginOutcome> SignInAsync(string userName, string password, CancellationToken ct = default)
    {
        userName = Text.Clean(userName);
        var user = await users.FindByUserNameAsync(userName, ct);
        if (user is null)
        {
            await audit.WriteAsync(userName, "auth.login", userName, "unknown user", false, ct);
            return new(LoginStatus.InvalidCredentials, null, "Incorrect username or password.");
        }
        if (user.IsDisabled)
        {
            await audit.WriteAsync(user.UserName, "auth.login", user.UserName, "account disabled", false, ct);
            return new(LoginStatus.Disabled, null, "This account is disabled. Contact an administrator.");
        }
        if (user.LockedUntil is { } until && until > DateTimeOffset.UtcNow)
        {
            await audit.WriteAsync(user.UserName, "auth.login", user.UserName, "locked out", false, ct);
            return new(LoginStatus.LockedOut, null, $"Too many failed attempts. Try again after {until.ToLocalTime():HH:mm}.");
        }
        if (user.ExternalProvider.Length > 0 || string.IsNullOrEmpty(user.PasswordHash))
        {
            await audit.WriteAsync(user.UserName, "auth.login", user.UserName, $"password sign-in refused for {user.ExternalProvider} account", false, ct);
            return new(LoginStatus.InvalidCredentials, null, "This account signs in with single sign-on.");
        }
        if (!hasher.Verify(user, user.PasswordHash, password, out var rehash))
        {
            user.FailedLoginCount++;
            var detail = $"bad password ({user.FailedLoginCount}/{MaxFailedAttempts})";
            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockedUntil = DateTimeOffset.UtcNow + LockoutDuration;
                user.FailedLoginCount = 0;
                detail += "; locked for 15 minutes";
            }
            await users.SaveAsync(user, ct);
            await audit.WriteAsync(user.UserName, "auth.login", user.UserName, detail, false, ct);
            return new(LoginStatus.InvalidCredentials, null, "Incorrect username or password.");
        }
        if (rehash) user.PasswordHash = hasher.Hash(user, password);
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(user.UserName, "auth.login", user.UserName, ct: ct);
        return new(LoginStatus.Success, user, "Signed in.");
    }

    /// <summary>
    /// Sign-in vouched for by the organisation's identity provider (OIDC or Windows). Matches the username case-insensitively;
    /// unknown users are created with the configured default role only when auto-creation is on. Local passwords are never used.
    /// </summary>
    /// <param name="groups">The identity provider's groups and app roles for this person (single sign-on); null for Windows sign-in.
    /// Mapped groups set the role at every sign-in; people in no mapped group keep their role (new accounts get the default),
    /// unless a mapped group is required.</param>
    public async Task<LoginOutcome> SignInExternalAsync(string provider, string userName, string displayName, string email,
        bool autoCreate, AppRole defaultRole, CancellationToken ct = default, IReadOnlyCollection<string>? groups = null)
    {
        userName = Text.Clean(userName);
        if (userName.Length is 0 or > 100) return new(LoginStatus.InvalidCredentials, null, "The identity provider did not return a usable username.");
        var identity = (await settings.GetAsync(ct)).Identity;
        var mapped = groups is null || identity.RoleMappings.Count == 0 ? null : RoleMapping.Resolve(groups, identity.RoleMappings);
        if (groups is not null && identity.RequireMappedGroup && mapped is null)
        {
            await audit.WriteAsync(userName, "auth.sso", userName, $"{provider}: in none of the mapped groups ({groups.Count} group(s) received)", false, ct);
            return new(LoginStatus.InvalidCredentials, null, "Your account is not in a group that has access to Daxora ETL. Ask an administrator to add you to one.");
        }
        var user = await users.FindByUserNameAsync(userName, ct);
        if (user is null)
        {
            if (!autoCreate)
            {
                await audit.WriteAsync(userName, "auth.sso", userName, $"{provider}: no matching user", false, ct);
                return new(LoginStatus.InvalidCredentials, null, $"{userName} has no account here. Ask an administrator to add you.");
            }
            if (defaultRole == AppRole.Administrator) defaultRole = AppRole.Viewer;
            var role = mapped ?? defaultRole;   // a mapped group may grant Administrator; the default never does
            user = new AppUser { UserName = userName, DisplayName = Text.Clean(displayName) is { Length: > 0 } d ? d : userName, Email = Text.Clean(email), Role = role, ExternalProvider = provider };
            await users.SaveAsync(user, ct);
            await audit.WriteAsync(userName, "auth.sso-provision", userName, $"{provider}: created as {role}{(mapped is null ? "" : " (from group mapping)")}", ct: ct);
        }
        // A local account with a password (such as the break-glass administrator) is never taken over by an identity
        // provider that sends the same name; it signs in with its password.
        if (user.ExternalProvider.Length == 0 && user.PasswordHash.Length > 0)
        {
            await audit.WriteAsync(user.UserName, "auth.sso", user.UserName, $"{provider}: refused, {user.UserName} is a local account with a password", false, ct);
            return new(LoginStatus.InvalidCredentials, null, $"{user.UserName} is a local Daxora ETL account; sign in with its password.");
        }
        if (user.IsDisabled)
        {
            await audit.WriteAsync(user.UserName, "auth.sso", user.UserName, $"{provider}: account disabled", false, ct);
            return new(LoginStatus.Disabled, null, "This account is disabled. Contact an administrator.");
        }
        if (mapped is { } newRole && newRole != user.Role)
        {
            var lastAdmin = user.Role == AppRole.Administrator && !(await users.ListAsync(ct)).Any(u => u.Id != user.Id && u.Role == AppRole.Administrator && !u.IsDisabled);
            if (lastAdmin)
                await audit.WriteAsync(user.UserName, "auth.sso-role", user.UserName, $"{provider}: groups map to {newRole}, but this is the last active administrator, so the role stays", false, ct);
            else
            {
                await audit.WriteAsync(user.UserName, "auth.sso-role", user.UserName, $"{provider}: role {user.Role} → {newRole} from group mapping", ct: ct);
                user.Role = newRole;
                user.SecurityStamp = Guid.NewGuid().ToString("N");
            }
        }
        user.LastLoginAt = DateTimeOffset.UtcNow;
        if (user.Email.Length == 0 && email.Length > 0) user.Email = Text.Clean(email);
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(user.UserName, "auth.sso", user.UserName, provider, ct: ct);
        return new(LoginStatus.Success, user, "Signed in.");
    }

    /// <summary>Used by the cookie validator on each request: is this sign-in still valid?</summary>
    public async Task<AppUser?> ValidateSessionAsync(Guid userId, string stamp, CancellationToken ct = default)
    {
        var user = await users.GetAsync(userId, ct);
        return user is null || user.IsDisabled || user.SecurityStamp != stamp ? null : user;
    }
}

internal static class UserFactory
{
    public static AppUser Build(NewUserInput input, IPasswordHasher hasher, IReadOnlyList<AppUser> existing)
    {
        var errors = new List<string>();
        var userName = Text.Clean(input.UserName);
        if (!System.Text.RegularExpressions.Regex.IsMatch(userName, @"^[A-Za-z0-9._\-@]{3,64}$"))
            errors.Add("Username must be 3 to 64 characters: letters, digits, dot, dash, underscore or @.");
        else if (existing.Any(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)))
            errors.Add($"The username '{userName}' is already taken.");
        var email = Text.Clean(input.Email);
        if (email.Length > 0 && !MailAddress.TryCreate(email, out _)) errors.Add("Email address is not valid.");
        errors.AddRange(PasswordPolicy.Validate(userName, input.Password));
        if (errors.Count > 0) throw new ValidationException(errors);

        var user = new AppUser
        {
            UserName = userName,
            DisplayName = Text.Clean(input.DisplayName) is { Length: > 0 } dn ? dn : userName,
            Email = email,
            Role = input.Role,
        };
        user.PasswordHash = hasher.Hash(user, input.Password);
        return user;
    }
}

public sealed class UserAppService(IUserRepository users, IPasswordHasher hasher, AccessGuard guard, AuditWriter audit)
{
    public async Task<IReadOnlyList<UserView>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageUsers, ct);
        return (await users.ListAsync(ct)).OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase).Select(ToView).ToList();
    }

    /// <summary>Active users for pickers such as ownership transfer.</summary>
    public async Task<IReadOnlyList<AppUser>> ListActiveAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageAllConnections, ct);
        return (await users.ListAsync(ct)).Where(u => !u.IsDisabled).OrderBy(u => u.UserName).ToList();
    }

    public async Task<UserView> CreateAsync(NewUserInput input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = UserFactory.Build(input, hasher, await users.ListAsync(ct));
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, "user.create", user.UserName, $"role={user.Role}", ct: ct);
        return ToView(user);
    }

    public async Task UpdateAsync(Guid id, string displayName, string email, AppRole role, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = await LoadAsync(id, ct);
        email = Text.Clean(email);
        if (email.Length > 0 && !MailAddress.TryCreate(email, out _)) throw new ValidationException("Email address is not valid.");
        if (user.Role == AppRole.Administrator && role != AppRole.Administrator)
            await EnsureAnotherActiveAdminAsync(user, "demote", ct);

        var roleChanged = user.Role != role;
        user.DisplayName = Text.Clean(displayName) is { Length: > 0 } dn ? dn : user.UserName;
        user.Email = email;
        user.Role = role;
        if (roleChanged) user.SecurityStamp = Guid.NewGuid().ToString("N");
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, "user.update", user.UserName, roleChanged ? $"role={role}" : "profile", ct: ct);
    }

    /// <summary>Grants or removes "can see sensitive data" (administrators always can). Takes effect on the user's next page load.</summary>
    public async Task SetSensitiveAccessAsync(Guid id, bool allowed, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = await LoadAsync(id, ct);
        if (user.Role == AppRole.Administrator) throw new ValidationException("Administrators always see sensitive data.");
        if (user.CanSeeSensitive == allowed) return;
        user.CanSeeSensitive = allowed;
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, allowed ? "user.sensitive-grant" : "user.sensitive-revoke", user.UserName, ct: ct);
    }

    public async Task SetDisabledAsync(Guid id, bool disabled, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = await LoadAsync(id, ct);
        if (disabled && user.Id == admin.Id) throw new ValidationException("You cannot disable your own account.");
        if (disabled && user.Role == AppRole.Administrator) await EnsureAnotherActiveAdminAsync(user, "disable", ct);
        user.IsDisabled = disabled;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, disabled ? "user.disable" : "user.enable", user.UserName, ct: ct);
    }

    /// <summary>Clears a lockout after too many failed sign-ins, without changing the password.</summary>
    public async Task UnlockAsync(Guid id, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = await LoadAsync(id, ct);
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, "user.unlock", user.UserName, ct: ct);
    }

    public async Task ResetPasswordAsync(Guid id, string newPassword, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var user = await LoadAsync(id, ct);
        if (user.ExternalProvider.Length > 0) throw new ValidationException($"'{user.UserName}' signs in through {user.ExternalProvider}; it has no local password.");
        SetPassword(user, newPassword);
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(admin.UserName, "user.reset-password", user.UserName, ct: ct);
    }

    /// <summary>Any signed-in user may change their own password.</summary>
    public async Task ChangeOwnPasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var me = await guard.RequireAsync(Permission.ViewPlatform, ct);
        if (!hasher.Verify(me, me.PasswordHash, currentPassword, out _))
            throw new ValidationException("Current password is incorrect.");
        SetPassword(me, newPassword);
        await users.SaveAsync(me, ct);
        await audit.WriteAsync(me.UserName, "user.change-password", me.UserName, ct: ct);
    }

    private void SetPassword(AppUser user, string password)
    {
        var errors = PasswordPolicy.Validate(user.UserName, password).ToList();
        if (errors.Count > 0) throw new ValidationException(errors);
        user.PasswordHash = hasher.Hash(user, password);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
    }

    private async Task EnsureAnotherActiveAdminAsync(AppUser user, string verb, CancellationToken ct)
    {
        var others = (await users.ListAsync(ct)).Count(u => u.Id != user.Id && u.Role == AppRole.Administrator && !u.IsDisabled);
        if (others == 0) throw new ValidationException($"Cannot {verb} the last active administrator.");
    }

    private async Task<AppUser> LoadAsync(Guid id, CancellationToken ct) =>
        await users.GetAsync(id, ct) ?? throw new NotFoundException("The user no longer exists.");

    private static UserView ToView(AppUser u) => new(u.Id, u.UserName, u.DisplayName, u.Email, u.Role, u.IsDisabled,
        u.CreatedAt, u.LastLoginAt, u.LockedUntil is { } l && l > DateTimeOffset.UtcNow, SensitiveAccess.Allowed(u));
}
