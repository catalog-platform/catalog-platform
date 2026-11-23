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
}
