using Catalog.Application.Auth;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// PBKDF2-HMAC-SHA512 do Identity V3 com a contagem de iterações da configuração (220.000), sempre sobre a senha em NFKC.
/// <c>SuccessRehashNeeded</c> sai do próprio hasher quando o hash gravado tem menos iterações.
/// </summary>
public sealed class NormalizingPasswordHasher(IOptions<AuthOptions> auth) : IPasswordHasher<AppUser>
{
    private readonly PasswordHasher<AppUser> _inner = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = auth.Value.PasswordIterations,
    }));

    public string HashPassword(AppUser user, string password) => _inner.HashPassword(user, PasswordPolicy.Normalize(password));

    public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword) =>
        _inner.VerifyHashedPassword(user, hashedPassword, PasswordPolicy.Normalize(providedPassword));
}

/// <summary>Aplica a política do ADR (NFKC, 12 a 256, comuns, identidade). As regras de composição do Identity ficam desligadas.</summary>
public sealed class PasswordPolicyValidator : IPasswordValidator<AppUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);
        var errors = PasswordPolicy.Validate(password, user.NormalizedEmail ?? EmailNormalizer.Normalize(user.Email));
        return Task.FromResult(errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed([.. errors.Select(e => new IdentityError { Code = "PasswordPolicy", Description = e })]));
    }
}

/// <summary>Nome de usuário e e-mail normalizados pela mesma função pura (minúsculas NFKC), não pelo maiúsculo do framework.</summary>
public sealed class EmailLookupNormalizer : ILookupNormalizer
{
    public string? NormalizeEmail(string? email) => email is null ? null : EmailNormalizer.Normalize(email);

    public string? NormalizeName(string? name) => name is null ? null : EmailNormalizer.Normalize(name);
}

/// <summary>Hash fictício de mesmo custo (iterações) para verificar a senha de um usuário inexistente: o caminho de código é o mesmo.</summary>
public sealed class DummyCredential(IPasswordHasher<AppUser> hasher)
{
    private readonly Lazy<string> _hash = new(() =>
        hasher.HashPassword(new AppUser(), Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))));

    public string Hash => _hash.Value;

    public AppUser User { get; } = new() { SecurityStamp = Guid.NewGuid().ToString("N") }; // o token de mentira também lê o stamp (mesmo trabalho)
}
