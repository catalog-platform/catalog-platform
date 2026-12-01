using Catalog.Application.PublicSite;

namespace Catalog.Application.Auth;

/// <summary>
/// Rate limit de login por origem (IP): janela fixa de 1 min em memória, por instância (a barreira entre instâncias é
/// <c>auth_lockout</c>). A tentativa seguinte ao limite recebe 429 <c>AUTH_RATE_LIMITED</c> com <c>Retry-After</c>.
/// O balde de AUDITORIA é um limitador PRÓPRIO (S5a): antes dividia o teto de 100.000 chaves com o do login, e um flood de origens
/// diferentes podia esgotar o das tentativas e negar login legítimo.
/// </summary>
public sealed class LoginRateLimiter(TimeProvider time, int perOriginPerMinute)
{
    private readonly FixedWindowRateLimiter _login = new(time, 100_000);
    private readonly FixedWindowRateLimiter _audit = new(time, 100_000);

    public FixedWindowRateLimiter LoginBucket => _login;

    public FixedWindowRateLimiter AuditBucket => _audit;

    public bool TryAcquire(string origin, out TimeSpan retryAfter)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        return _login.TryAcquire(origin, perOriginPerMinute, TimeSpan.FromMinutes(1), out retryAfter);
    }

    /// <summary>
    /// Permite gravar NO MÁXIMO um <c>login_rate_limited</c> por origem por minuto: a trilha existe sem que o 429 vire amplificador de
    /// escrita no banco (um flood de 10.000 requisições grava uma linha por minuto por IP).
    /// </summary>
    public bool TryAcquireAudit(string origin)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        return _audit.TryAcquire(origin, 1, TimeSpan.FromMinutes(1), out _);
    }
}

/// <summary>
/// Limites em memória (por instância, janela fixa) das demais rotas de abuso: pedido e confirmação de redefinição, 2º fator, avisos.
/// Cada balde é um limitador próprio (espaços de chaves separados). Nenhum limite por identificador devolve resposta diferente
/// para conta existente e inexistente: a chave é o HMAC do e-mail normalizado nos dois casos.
/// </summary>
public sealed class AuthAbuseLimiter(TimeProvider time, AuthOptions options)
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly FixedWindowRateLimiter _resetIp = new(time, 100_000);
    private readonly FixedWindowRateLimiter _resetIdentifier = new(time, 100_000);
    private readonly FixedWindowRateLimiter _resetConfirm = new(time, 100_000);
    private readonly FixedWindowRateLimiter _twoFactor = new(time, 100_000);
    private readonly FixedWindowRateLimiter _lockNotice = new(time, 100_000);
    private readonly FixedWindowRateLimiter _mutations = new(time, 100_000);

    public bool TryAcquireResetRequest(string origin, out TimeSpan retryAfter) =>
        _resetIp.TryAcquire(origin, options.Reset.RequestsPerIpPerHour, Hour, out retryAfter);

    /// <summary>Por identificador: excedido NÃO muda a resposta (só deixa de enviar), igual para conta existente e inexistente.</summary>
    public bool TryAcquireResetIdentifier(string identifierKey) =>
        _resetIdentifier.TryAcquire(identifierKey, options.Reset.RequestsPerIdentifierPerHour, Hour, out _);

    public bool TryAcquireResetConfirm(string origin, out TimeSpan retryAfter) =>
        _resetConfirm.TryAcquire(origin, options.Reset.ConfirmPerIpPerHour, Hour, out retryAfter);

    public bool TryAcquireTwoFactor(string origin, out TimeSpan retryAfter) =>
        _twoFactor.TryAcquire(origin, options.TwoFactor.PerOriginPerMinute, Minute, out retryAfter);

    /// <summary>Mutação administrativa de um usuário (papel, remoção, grants): janela de 1 min por usuário.</summary>
    public bool TryAcquireMutation(Guid userId, out TimeSpan retryAfter) =>
        _mutations.TryAcquire(userId.ToString("N"), options.Mutations.PerUserPerMinute, Minute, out retryAfter);

    public bool TryAcquireLockNotice(string identifierKey) =>
        _lockNotice.TryAcquire(identifierKey, options.Email.LockNoticesPerIdentifierPerHour, Hour, out _);
}

/// <summary>
/// Semáforo GLOBAL do PBKDF2 (por instância): limita as verificações/hashes de senha simultâneos para o CPU não saturar com um
/// flood de logins. Sem vaga em <see cref="AuthOptions.HashingOptions.QueueTimeout"/> a operação é RECUSADA (503, fail-closed):
/// nunca cai para "sem hash".
/// </summary>
public sealed class PasswordHashGate(AuthOptions.HashingOptions options) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(options.MaxConcurrency, options.MaxConcurrency);

    public int Available => _slots.CurrentCount;

    /// <summary>Uma vaga, ou nulo se não houve em tempo. O chamador DEVE liberar (<c>using</c>).</summary>
    public async Task<IDisposable?> TryEnterAsync(CancellationToken cancellationToken)
    {
        return await _slots.WaitAsync(options.QueueTimeout, cancellationToken).ConfigureAwait(false) ? new Lease(_slots) : null;
    }

    public void Dispose() => _slots.Dispose();

    private sealed class Lease(SemaphoreSlim slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
