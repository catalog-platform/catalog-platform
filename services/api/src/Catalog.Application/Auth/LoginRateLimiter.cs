using Catalog.Application.PublicSite;

namespace Catalog.Application.Auth;

/// <summary>
/// Rate limit de login por origem (IP): janela fixa de 1 min em memória, por instância (a barreira entre instâncias é
/// <c>auth_lockout</c>). A tentativa seguinte ao limite recebe 429 <c>AUTH_RATE_LIMITED</c> com <c>Retry-After</c>.
/// </summary>
public sealed class LoginRateLimiter(FixedWindowRateLimiter limiter, int perOriginPerMinute)
{
    public bool TryAcquire(string origin, out TimeSpan retryAfter)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        return limiter.TryAcquire("login:" + origin, perOriginPerMinute, TimeSpan.FromMinutes(1), out retryAfter);
    }

    /// <summary>
    /// Permite gravar NO MÁXIMO um <c>login_rate_limited</c> por origem por minuto: a trilha existe sem que o 429 vire amplificador de
    /// escrita no banco (um flood de 10.000 requisições grava uma linha por minuto por IP).
    /// </summary>
    public bool TryAcquireAudit(string origin)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        return limiter.TryAcquire("login-rl-audit:" + origin, 1, TimeSpan.FromMinutes(1), out _);
    }
}
