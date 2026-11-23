using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Verificação de credenciais com resposta e CAMINHO únicos (T11): e-mail inexistente, senha errada, conta bloqueada, e-mail
/// não confirmado e usuário desativado fazem exatamente uma consulta de usuário, um <c>VerifyHashedPassword</c> e a mesma
/// contagem em <c>auth_lockout</c> (por <c>identifier_hash</c>), e devolvem o MESMO <c>AUTH_INVALID_CREDENTIALS</c>.
/// </summary>
public sealed class LoginService(
    UserManager<AppUser> users,
    IPasswordHasher<AppUser> hasher,
    DummyCredential dummy,
    ILockoutStore lockouts,
    IdentifierHasher identifiers,
    IAuthEventWriter events,
    TimeProvider time)
{
    public sealed record Verified(AppUser User, byte[] IdentifierHash);

    public async Task<Result<Verified>> VerifyAsync(string? email, string? password, string? ip, string? traceId, CancellationToken cancellationToken)
    {
        var normalized = EmailNormalizer.Normalize(email);
        var identifier = identifiers.Hash(normalized);
        var locked = LockoutPolicy.IsLocked(await lockouts.GetAsync(identifier, cancellationToken).ConfigureAwait(false), time.GetUtcNow());

        var user = normalized.Length == 0 ? null : await users.FindByEmailAsync(normalized).ConfigureAwait(false);

        // O MESMO caminho para existente e inexistente: sempre exatamente uma verificação, contra o hash real ou o fictício.
        var verification = hasher.VerifyHashedPassword(
            user ?? dummy.User,
            user?.PasswordHash ?? dummy.Hash,
            password ?? string.Empty);

        var accepted = verification != PasswordVerificationResult.Failed
            && !locked
            && user is { EmailConfirmed: true, IsActive: true };

        if (!accepted || user is null)
        {
            // Sempre a mesma escrita (T11: mesmo número de consultas). Com bloqueio ativo a política devolve o estado inalterado:
            // a tentativa durante o bloqueio não soma nem estende.
            await lockouts.RegisterFailureAsync(identifier, cancellationToken).ConfigureAwait(false);

            await events.WriteAsync(locked ? AuthEventKinds.LoginBlocked : AuthEventKinds.LoginFailed, user?.Id, identifier, ip, traceId, cancellationToken).ConfigureAwait(false);
            return Result<Verified>.Fail(ErrorCatalog.Get(ErrorCodes.AuthInvalidCredentials));
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password!);
            var update = await users.UpdateAsync(user).ConfigureAwait(false);
            if (!update.Succeeded)
            {
                throw new InvalidOperationException("Falha ao regravar o hash da senha.");
            }
        }

        await lockouts.ClearAsync(identifier, cancellationToken).ConfigureAwait(false);
        return Result<Verified>.Ok(new Verified(user, identifier));
    }
}
