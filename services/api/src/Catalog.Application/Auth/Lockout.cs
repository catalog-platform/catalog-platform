namespace Catalog.Application.Auth;

/// <summary>Estado de uma linha de <c>auth_lockout</c>. <paramref name="Level"/> é o degrau do bloqueio crescente (0 = nenhum ainda).</summary>
public sealed record LockoutState(int FailedCount, DateTimeOffset? LockedUntil, DateTimeOffset WindowStartedAt, int Level = 0);

/// <summary>Regra de uma contagem: N falhas na janela bloqueiam pelo degrau do backoff (o último é o teto).</summary>
public sealed record LockoutRule(int MaxFailures, TimeSpan Window, IReadOnlyList<TimeSpan> Backoff, TimeSpan BackoffReset)
{
    /// <summary>Par (identificador + IP): o atacante só bloqueia a SI MESMO, a partir do próprio IP.</summary>
    public static LockoutRule ForPair(AuthOptions.LockoutOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.MaxFailures, o.Window, o.Backoff, o.BackoffReset);
    }

    /// <summary>Identificador (qualquer origem): teto do brute force distribuído; limite maior para derrubar a conta exigir vários IPs.</summary>
    public static LockoutRule ForIdentifier(AuthOptions.LockoutOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.MaxFailuresPerIdentifier, o.Window, o.Backoff, o.BackoffReset);
    }

    /// <summary>2º fator: bloqueio fixo (um degrau só), por usuário, independente do de senha.</summary>
    public static LockoutRule ForTwoFactor(AuthOptions.TwoFactorOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.MaxFailures, o.Window, [o.LockDuration], o.LockDuration);
    }
}

/// <summary>
/// Regra pura do lockout (ADR-0003 a): N falhas na janela bloqueiam; o bloqueio CRESCE em degraus (backoff) a cada bloqueio seguinte
/// e volta ao primeiro degrau após <see cref="LockoutRule.BackoffReset"/> sem novo bloqueio. Só falhas fora do bloqueio contam; ao fim do
/// bloqueio a contagem recomeça (cada ciclo exige N falhas novas).
/// </summary>
public static class LockoutPolicy
{
    public static bool IsLocked(LockoutState? state, DateTimeOffset now) => state?.LockedUntil is { } until && until > now;

    /// <summary>Próximo estado após uma falha em <paramref name="now"/>. Se já bloqueado, não muda (não estende o bloqueio).</summary>
    public static LockoutState RegisterFailure(LockoutState? state, DateTimeOffset now, LockoutRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (state is null)
        {
            return Step(rule, level: 0, previousLock: null, count: 1, windowStart: now, now);
        }

        if (IsLocked(state, now))
        {
            return state;
        }

        var level = state.Level;
        if (state.LockedUntil is { } previous && previous + rule.BackoffReset <= now)
        {
            level = 0; // período calmo: o degrau volta ao primeiro
        }

        var fresh = (state.WindowStartedAt + rule.Window <= now) || (state.LockedUntil is { } ended && ended <= now && ended > state.WindowStartedAt);
        return fresh
            ? Step(rule, level, state.LockedUntil, count: 1, windowStart: now, now)
            : Step(rule, level, state.LockedUntil, state.FailedCount + 1, state.WindowStartedAt, now);
    }

    private static LockoutState Step(LockoutRule rule, int level, DateTimeOffset? previousLock, int count, DateTimeOffset windowStart, DateTimeOffset now)
    {
        if (count < rule.MaxFailures)
        {
            return new LockoutState(count, previousLock, windowStart, level);
        }

        var next = Math.Min(level + 1, rule.Backoff.Count);
        return new LockoutState(count, now + rule.Backoff[next - 1], windowStart, next);
    }
}

/// <summary>Resultado de <see cref="ILockoutStore.AttemptAsync"/>: <c>Blocked</c> = alguma chave já estava bloqueada; <c>Accepted</c> = credencial válida e sem bloqueio.</summary>
public sealed record AttemptResult(IReadOnlyList<FailureResult> Results, bool Blocked, bool Accepted);

/// <summary>Antes e depois de uma falha registrada (para saber se ESTA falha produziu o bloqueio).</summary>
public sealed record FailureResult(LockoutState? Before, LockoutState After)
{
    public bool JustLocked(DateTimeOffset now) => !LockoutPolicy.IsLocked(Before, now) && LockoutPolicy.IsLocked(After, now);
}

/// <summary>
/// Armazém compartilhado entre instâncias (banco, <c>auth_lockout</c>). Agnóstico à regra: cada chave (hash de 32 bytes) leva a sua.
/// O registro é atômico (linhas travadas em ordem fixa, na mesma transação).
/// </summary>
public interface ILockoutStore
{
    /// <summary>Estados das chaves, na mesma ordem (nulo = sem linha). UMA consulta.</summary>
    Task<IReadOnlyList<LockoutState?>> GetAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken);

    /// <summary>Registra uma falha em cada chave atomicamente e devolve antes/depois, na ordem recebida.</summary>
    /// <remarks>
    /// <c>SkipWhenOtherBlocked</c>: a chave NÃO soma a tentativa se outra chave do mesmo lote já estava bloqueada (decidido na MESMA transação,
    /// com todas as linhas travadas). Usado no identificador: tentativas de um par (conta + IP) já bloqueado não contam para a conta inteira,
    /// senão UM IP derrubaria a conta de qualquer pessoa.
    /// </remarks>
    Task<IReadOnlyList<FailureResult>> RegisterFailureAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked)> entries, CancellationToken cancellationToken);

    /// <summary>
    /// Decide UMA tentativa de senha atomicamente, DEPOIS de a senha ter sido avaliada (o veredito não depende do banco): trava todas as linhas
    /// (ordem fixa de chave), lê o estado e, na MESMA transação, (a) se a credencial é válida e nenhuma chave está bloqueada, ACEITA e apaga as
    /// chaves marcadas <c>ClearOnSuccess</c> (o par), sem somar nada; (b) senão, soma a falha como em <see cref="RegisterFailureAsync"/>
    /// (inclusive credencial válida que chega com bloqueio ativo: recusada). Credencial válida em voo NUNCA conta como falha (não há reserva
    /// a devolver), e rajada paralela de erradas não passa do limite (a decisão é serializada pelas linhas travadas).
    /// </summary>
    Task<AttemptResult> AttemptAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked, bool ClearOnSuccess)> entries, bool credentialValid, CancellationToken cancellationToken);

    /// <summary>Zera as chaves (login válido: só o PAR; redefinição de senha: par e conta). Apaga em ordem fixa de chave (sem deadlock com o registro).</summary>
    Task ClearAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken);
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

    // S5a
    public const string PasswordResetRequested = "password_reset_requested";
    public const string PasswordResetCompleted = "password_reset_completed";
    public const string PasswordResetFailed = "password_reset_failed";
    public const string Reauthenticated = "reauthenticated";
    public const string TwoFactorSucceeded = "two_factor_succeeded";
    public const string TwoFactorFailed = "two_factor_failed";
    public const string TwoFactorBlocked = "two_factor_blocked";
    public const string RecoveryCodeUsed = "recovery_code_used";
    public const string MfaEnrollmentStarted = "mfa_enrollment_started";
    public const string MfaEnabled = "mfa_enabled";
    public const string MfaDisabled = "mfa_disabled";
    public const string RecoveryCodesRegenerated = "recovery_codes_regenerated";
}

/// <summary>Registro de <c>auth_event</c>: sem senha, token nem e-mail em texto (só <c>identifier_hash</c>).</summary>
public interface IAuthEventWriter
{
    Task WriteAsync(string kind, Guid? userId, byte[]? identifierHash, string? ip, string? traceId, CancellationToken cancellationToken);
}
