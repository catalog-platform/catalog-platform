using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Verificação de credenciais com resposta e CAMINHO únicos (T11): e-mail inexistente, senha errada, conta bloqueada, e-mail
/// não confirmado e usuário desativado fazem exatamente uma consulta de usuário, um <c>VerifyHashedPassword</c> e a mesma
/// contagem em <c>auth_lockout</c>, e devolvem o MESMO <c>AUTH_INVALID_CREDENTIALS</c>.
/// </summary>
/// <remarks>
/// S5a: a contagem é dupla. Por PAR (identificador + IP, 5 falhas) e por IDENTIFICADOR (qualquer origem, 20 falhas), com bloqueio em
/// degraus (1, 5, 15 min). Quem erra a senha de outra pessoa bloqueia só o próprio par; para derrubar a conta é preciso vários IPs.
/// O PBKDF2 roda atrás do semáforo global (<see cref="PasswordHashGate"/>): sem vaga, 503 (fail-closed) ANTES de contar qualquer falha.
/// </remarks>
public sealed class LoginService(
    UserManager<AppUser> users,
    IPasswordHasher<AppUser> hasher,
    DummyCredential dummy,
    ILockoutStore lockouts,
    IdentifierHasher identifiers,
    IAuthEventWriter events,
    PasswordHashGate gate,
    SecurityNotifier notifier,
    IOptions<AuthOptions> options,
    TimeProvider time)
{
    public sealed record Verified(AppUser User, byte[] IdentifierHash);

    public async Task<Result<Verified>> VerifyAsync(string? email, string? password, string? ip, string? traceId, CancellationToken cancellationToken)
    {
        var normalized = EmailNormalizer.Normalize(email);
        var user = normalized.Length == 0 ? null : await users.FindByEmailAsync(normalized).ConfigureAwait(false);
        return await CheckAsync(user, normalized, password, ip, traceId, clearOnSuccess: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reautenticação (sessão já aberta): mesma verificação, contagem e semáforo do login.</summary>
    public async Task<Result> ReauthenticateAsync(AppUser user, string? password, string? ip, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var result = await CheckAsync(user, user.NormalizedEmail ?? EmailNormalizer.Normalize(user.Email), password, ip, traceId, clearOnSuccess: false, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? Result.Ok() : Result.Fail(result.Error!);
    }

    private async Task<Result<Verified>> CheckAsync(
        AppUser? user, string normalized, string? password, string? ip, string? traceId, bool clearOnSuccess, CancellationToken cancellationToken)
    {
        var origin = string.IsNullOrEmpty(ip) ? "unknown" : ip;
        var identifier = identifiers.Hash(normalized);
        var pair = identifiers.HashPair(normalized, origin);
        var now = time.GetUtcNow();
        var states = await lockouts.GetAsync([identifier, pair], cancellationToken).ConfigureAwait(false);
        var locked = LockoutPolicy.IsLocked(states[0], now) || LockoutPolicy.IsLocked(states[1], now);

        // Sem vaga no semáforo do PBKDF2: recusa (503) SEM contar falha. Vale para toda causa, então não há oráculo.
        using var lease = await gate.TryEnterAsync(cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return Result<Verified>.Fail(ErrorCatalog.Get(ErrorCodes.ServiceUnavailable));
        }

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
            var lockout = options.Value.Lockout;
            var results = await lockouts.RegisterFailureAsync(
                [(identifier, LockoutRule.ForIdentifier(lockout)), (pair, LockoutRule.ForPair(lockout))], cancellationToken).ConfigureAwait(false);

            await events.WriteAsync(locked ? AuthEventKinds.LoginBlocked : AuthEventKinds.LoginFailed, user?.Id, identifier, origin, traceId, cancellationToken).ConfigureAwait(false);

            // Aviso ao TITULAR quando esta falha produziu um bloqueio (só conta real, confirmada e ativa; em memória, sem consulta).
            if (user is { EmailConfirmed: true, IsActive: true } && results.Any(r => r.JustLocked(now)))
            {
                notifier.LockNotice(EmailKind.AccountLocked, user.Email, identifier);
            }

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

        if (clearOnSuccess)
        {
            await lockouts.ClearAsync([identifier, pair], cancellationToken).ConfigureAwait(false);
        }

        return Result<Verified>.Ok(new Verified(user, identifier));
    }
}
