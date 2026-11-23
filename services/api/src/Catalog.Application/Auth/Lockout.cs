namespace Catalog.Application.Auth;

/// <summary>Estado de <c>auth_lockout</c> de um identificador.</summary>
public sealed record LockoutState(int FailedCount, DateTimeOffset? LockedUntil, DateTimeOffset WindowStartedAt);

/// <summary>
/// Regra pura do lockout (ADR-0003 a): N falhas na janela bloqueiam pela duração; só falhas fora do bloqueio contam;
/// janela vencida recomeça a contagem. Única fonte de lockout (o nativo do Identity fica desligado).
/// </summary>
public static class LockoutPolicy
{
    public static bool IsLocked(LockoutState? state, DateTimeOffset now) => state?.LockedUntil is { } until && until > now;

    /// <summary>Próximo estado após uma falha em <paramref name="now"/>. Se já bloqueado, não muda (não estende o bloqueio).</summary>
    public static LockoutState RegisterFailure(LockoutState? state, DateTimeOffset now, AuthOptions.LockoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (state is null)
        {
            return Next(1, now, now, options);
        }

        if (IsLocked(state, now))
        {
            return state;
        }

        var windowExpired = state.WindowStartedAt + options.Window <= now;
        return windowExpired ? Next(1, now, now, options) : Next(state.FailedCount + 1, state.WindowStartedAt, now, options);
    }

    private static LockoutState Next(int count, DateTimeOffset windowStart, DateTimeOffset now, AuthOptions.LockoutOptions options) =>
        new(count, count >= options.MaxFailures ? now + options.Duration : null, windowStart);
}

/// <summary>Armazém compartilhado entre instâncias (banco). O registro de falha é atômico (linha travada na transação).</summary>
public interface ILockoutStore
{
    Task<LockoutState?> GetAsync(byte[] identifierHash, CancellationToken cancellationToken);

    /// <summary>Registra uma falha atomicamente e devolve o estado resultante.</summary>
    Task<LockoutState> RegisterFailureAsync(byte[] identifierHash, CancellationToken cancellationToken);

    /// <summary>Zera o contador após login válido.</summary>
    Task ClearAsync(byte[] identifierHash, CancellationToken cancellationToken);
}

public static class AuthEventKinds
{
    public const string LoginSucceeded = "login_succeeded";
    public const string LoginFailed = "login_failed";
    public const string LoginBlocked = "login_blocked";
    public const string LoginRateLimited = "login_rate_limited";
    public const string TwoFactorRequired = "login_two_factor_required";
    public const string Logout = "logout";
    public const string LogoutAll = "logout_all";
}

/// <summary>Registro de <c>auth_event</c>: sem senha, token nem e-mail em texto (só <c>identifier_hash</c>).</summary>
public interface IAuthEventWriter
{
    Task WriteAsync(string kind, Guid? userId, byte[]? identifierHash, string? ip, string? traceId, CancellationToken cancellationToken);
}
