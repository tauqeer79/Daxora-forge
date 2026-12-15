using DataEngineering.Application;
using DataEngineering.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace DataEngineering.Infrastructure.Security;

/// <summary>ASP.NET Data Protection (AES-256-CBC + HMACSHA256, rotating keys). Keys live under App_Data/keys and are DPAPI-wrapped on Windows.</summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _default = provider.CreateProtector("DataEngineering.Secrets.v1");

    // Each tenant gets its own purpose, so one tenant's ciphertext cannot be decrypted in another tenant's context.
    private IDataProtector _protector => TenantContext.Current == TenantContext.Default ? _default : _default.CreateProtector("tenant:" + TenantContext.Current);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedValue)
    {
        try { return _protector.Unprotect(protectedValue); }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new ValidationException("A stored secret can no longer be decrypted (the key ring changed). Re-enter the secret and save.");
        }
    }
}

/// <summary>PBKDF2 with HMAC-SHA512 and 100,000 iterations (ASP.NET Core Identity v3 format).</summary>
public sealed class IdentityPasswordHasher : Application.IPasswordHasher
{
    private readonly PasswordHasher<AppUser> _inner = new();

    public string Hash(AppUser user, string password) => _inner.HashPassword(user, password);

    public bool Verify(AppUser user, string hash, string password, out bool needsRehash)
    {
        var r = _inner.VerifyHashedPassword(user, hash, password);
        needsRehash = r == PasswordVerificationResult.SuccessRehashNeeded;
        return r != PasswordVerificationResult.Failed;
    }
}
