using System.Buffers.Text;
using System.Security.Cryptography;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

public enum SecondFactorKind
{
    Totp,
    Recovery,
}

/// <summary>Cadastro iniciado: o segredo e a URI aparecem SÓ nesta resposta (nunca em log, evento nem banco em texto).</summary>
public sealed record EnrollmentStart(string Secret, string OtpAuthUri);

public sealed record MfaStatus(bool Enabled, bool Pending, int RecoveryCodesRemaining);

/// <summary>
/// 2º fator TOTP (ADR a, I2): cadastro (segredo, URI, confirmação com o 1º código), verificação com anti-reuso do passo, códigos de
/// recuperação em hash e uso único, lockout PRÓPRIO (5 erros bloqueiam 15 min, independente do de senha) e desativação/regeneração com
/// senha + 2º fator. A chave TOTP só existe PROTEGIDA no banco (Data Protection, protetor por usuário).
/// </summary>
public sealed class MfaService(
    UserManager<AppUser> users,
    IMfaStore store,
    IDataProtectionProvider protection,
    IdentifierHasher identifiers,
    ILockoutStore lockouts,
    IAuthEventWriter events,
    SecurityNotifier notifier,
    LoginService login,
    IOptions<AuthOptions> options,
    TimeProvider time,
    ILogger<MfaService> logger)
{
    private IDataProtector ProtectorFor(Guid userId) => protection.CreateProtector("catalog.totp.v1", userId.ToString("N"));

    public async Task<MfaStatus> StatusAsync(AppUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var record = await store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return new MfaStatus(user.TwoFactorEnabled, !user.TwoFactorEnabled && record?.ProtectedKey is not null, record?.RecoveryCodesRemaining ?? 0);
    }

    /// <summary>Gera (ou troca, enquanto pendente) o segredo. Com o 2º fator já ativo: <c>MFA_STATE_INVALID</c> (desative antes).</summary>
    public async Task<Result<EnrollmentStart>> BeginEnrollmentAsync(AppUser user, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.TwoFactorEnabled)
        {
            return Result<EnrollmentStart>.Fail(ErrorCatalog.Get(ErrorCodes.MfaStateInvalid));
        }

        var secret = Totp.NewSecret();
        var protectedKey = Base64Url.EncodeToString(ProtectorFor(user.Id).Protect(secret));
        if (!await store.SetPendingKeyAsync(user.Id, protectedKey, cancellationToken).ConfigureAwait(false))
        {
            return Result<EnrollmentStart>.Fail(ErrorCatalog.Get(ErrorCodes.MfaStateInvalid));
        }

        await events.WriteAsync(AuthEventKinds.MfaEnrollmentStarted, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
        var account = user.Email ?? user.Id.ToString("N");
        return Result<EnrollmentStart>.Ok(new EnrollmentStart(Base32.Encode(secret), Totp.ProvisioningUri(options.Value.TwoFactor.Issuer, account, secret)));
    }

    /// <summary>Confirma com o 1º código, ativa, rotaciona o stamp e devolve os códigos de recuperação UMA vez.</summary>
    public async Task<Result<IReadOnlyList<string>>> ConfirmEnrollmentAsync(AppUser user, string? code, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var record = await store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
        if (user.TwoFactorEnabled || record?.ProtectedKey is null)
        {
            return Result<IReadOnlyList<string>>.Fail(ErrorCatalog.Get(ErrorCodes.MfaStateInvalid));
        }

        // O código de confirmação também conta no lockout do 2º fator (sessão roubada não adivinha 10^6 códigos).
        var verified = await VerifyAsync(user, code, origin, traceId, enrolling: true, cancellationToken).ConfigureAwait(false);
        if (!verified.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Fail(verified.Error!);
        }

        var codes = RecoveryCodes.Generate();
        await store.EnableAsync(user.Id, verified.Value.Step, [.. codes.Select(c => HashCode(user.Id, c))], cancellationToken).ConfigureAwait(false);
        var enabled = await users.SetTwoFactorEnabledAsync(user, true).ConfigureAwait(false); // também rotaciona o SecurityStamp
        if (!enabled.Succeeded)
        {
            throw new InvalidOperationException("Falha ao ativar o 2º fator.");
        }

        await events.WriteAsync(AuthEventKinds.MfaEnabled, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
        notifier.Notice(EmailKind.MfaEnabled, user.Email);
        return Result<IReadOnlyList<string>>.Ok(codes);
    }

    /// <summary>Desativa: exige a senha E o 2º fator (TOTP ou recuperação). Operador não desativa (MFA obrigatório).</summary>
    public async Task<Result> DisableAsync(AppUser user, string? password, string? code, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.TwoFactorEnabled || user.IsOperator)
        {
            return Result.Fail(ErrorCatalog.Get(ErrorCodes.MfaStateInvalid));
        }

        var proven = await ProveAsync(user, password, code, origin, traceId, cancellationToken).ConfigureAwait(false);
        if (!proven.IsSuccess)
        {
            return Result.Fail(proven.Error!);
        }

        var disabled = await users.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false); // rotaciona o SecurityStamp
        if (!disabled.Succeeded)
        {
            throw new InvalidOperationException("Falha ao desativar o 2º fator.");
        }

        await store.ClearAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await events.WriteAsync(AuthEventKinds.MfaDisabled, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
        notifier.Notice(EmailKind.MfaDisabled, user.Email);
        return Result.Ok();
    }

    /// <summary>Gera um conjunto NOVO de códigos de recuperação (os antigos deixam de valer): exige senha + 2º fator.</summary>
    public async Task<Result<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(AppUser user, string? password, string? code, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.TwoFactorEnabled)
        {
            return Result<IReadOnlyList<string>>.Fail(ErrorCatalog.Get(ErrorCodes.MfaStateInvalid));
        }

        var proven = await ProveAsync(user, password, code, origin, traceId, cancellationToken).ConfigureAwait(false);
        if (!proven.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Fail(proven.Error!);
        }

        var codes = RecoveryCodes.Generate();
        await store.ReplaceRecoveryCodesAsync(user.Id, [.. codes.Select(c => HashCode(user.Id, c))], cancellationToken).ConfigureAwait(false);
        var stamp = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        if (!stamp.Succeeded)
        {
            throw new InvalidOperationException("Falha ao rotacionar o SecurityStamp.");
        }

        await events.WriteAsync(AuthEventKinds.RecoveryCodesRegenerated, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
        notifier.Notice(EmailKind.RecoveryCodesRegenerated, user.Email);
        return Result<IReadOnlyList<string>>.Ok(codes);
    }

    /// <summary>Segredo novo em memória (CLI): nada é gravado até <see cref="ActivateFromCliAsync"/> confirmar o primeiro código.</summary>
    public EnrollmentStart NewSecretForCli(AppUser user, out byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(user);
        secret = Totp.NewSecret();
        return new EnrollmentStart(Base32.Encode(secret), Totp.ProvisioningUri(options.Value.TwoFactor.Issuer, user.Email ?? user.Id.ToString("N"), secret));
    }

    /// <summary>
    /// Cadastro/troca pela CLI de plataforma: o código é conferido EM MEMÓRIA contra o segredo novo; só se bater, grava numa única transação
    /// (chave protegida, passo, códigos novos) e rotaciona o stamp. Com 2º fator já ativo, um código errado NÃO apaga o antigo (troca atômica)
    /// e erro de digitação NÃO conta no lockout do titular (a CLI exige acesso à infraestrutura). Devolve os códigos de recuperação, ou nulo.
    /// </summary>
    public async Task<IReadOnlyList<string>?> ActivateFromCliAsync(AppUser user, byte[] secret, string? code, string? origin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(secret);
        if (Totp.Verify(secret, code, time.GetUtcNow(), null, options.Value.TwoFactor.Tolerance) is not { } step)
        {
            return null;
        }

        var wasEnabled = user.TwoFactorEnabled;
        var codes = RecoveryCodes.Generate();
        await store.ActivateAsync(user.Id, Base64Url.EncodeToString(ProtectorFor(user.Id).Protect(secret)), step, [.. codes.Select(c => HashCode(user.Id, c))], Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false); // chave, flag e stamp: UMA transação

        await events.WriteAsync(AuthEventKinds.MfaEnabled, user.Id, null, origin, null, cancellationToken).ConfigureAwait(false);
        notifier.Notice(wasEnabled ? EmailKind.MfaReplaced : EmailKind.MfaEnabled, user.Email); // avisa o titular (porta de e-mail; hoje falsa)
        return codes;
    }

    /// <summary>
    /// Desativa/limpa o 2º fator SEM senha nem código: só para a CLI de plataforma (<c>enroll-mfa --replace</c>), que exige acesso à
    /// infraestrutura (credenciais do banco). Nenhuma rota HTTP chama isto. Rotaciona o stamp (derruba as sessões).
    /// </summary>
    public async Task ResetAsync(AppUser user, string? origin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.TwoFactorEnabled)
        {
            var disabled = await users.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false);
            if (!disabled.Succeeded)
            {
                throw new InvalidOperationException("Falha ao desativar o 2º fator.");
            }
        }

        await store.ClearAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await events.WriteAsync(AuthEventKinds.MfaDisabled, user.Id, null, origin, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Verificação do 2º fator no login e nas ações sensíveis. Erro único <c>MFA_CODE_INVALID</c> (errado, reusado ou bloqueado).</summary>
    public async Task<Result<SecondFactorKind>> VerifySecondFactorAsync(AppUser user, string? code, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.TwoFactorEnabled)
        {
            return Result<SecondFactorKind>.Fail(ErrorCatalog.Get(ErrorCodes.MfaCodeInvalid));
        }

        var verified = await VerifyAsync(user, code, origin, traceId, enrolling: false, cancellationToken).ConfigureAwait(false);
        return verified.IsSuccess ? Result<SecondFactorKind>.Ok(verified.Value.Kind) : Result<SecondFactorKind>.Fail(verified.Error!);
    }

    private sealed record Accepted(SecondFactorKind Kind, long Step);

    private async Task<Result> ProveAsync(AppUser user, string? password, string? code, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        var reauth = await login.ReauthenticateAsync(user, password, origin, traceId, cancellationToken).ConfigureAwait(false);
        if (!reauth.IsSuccess)
        {
            return reauth;
        }

        var second = await VerifySecondFactorAsync(user, code, origin, traceId, cancellationToken).ConfigureAwait(false);
        return second.IsSuccess ? Result.Ok() : Result.Fail(second.Error!);
    }

    private async Task<Result<Accepted>> VerifyAsync(AppUser user, string? code, string? origin, string? traceId, bool enrolling, CancellationToken cancellationToken)
    {
        var key = identifiers.HashTwoFactor(user.Id);
        var rule = LockoutRule.ForTwoFactor(options.Value.TwoFactor);
        var now = time.GetUtcNow();

        // RESERVA ATÔMICA (revisão S5a): a tentativa é contada ANTES de avaliar o código; o mesmo UPDATE diz se já estava bloqueado.
        // Rajada paralela de códigos errados não passa do limite; acerto desfaz a reserva (Clear).
        var reservation = await lockouts.RegisterFailureAsync([(key, rule, false)], cancellationToken).ConfigureAwait(false);
        if (LockoutPolicy.IsLocked(reservation[0].Before, now))
        {
            // Bloqueado: nem o código certo vale, e a tentativa não consome passo nem estende o bloqueio.
            await events.WriteAsync(AuthEventKinds.TwoFactorBlocked, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
            return Result<Accepted>.Fail(ErrorCatalog.Get(ErrorCodes.MfaCodeInvalid));
        }

        var accepted = await TryAcceptAsync(user, code, enrolling, cancellationToken).ConfigureAwait(false);
        if (accepted is null)
        {
            await events.WriteAsync(AuthEventKinds.TwoFactorFailed, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
            if (reservation[0].JustLocked(now))
            {
                await events.WriteAsync(AuthEventKinds.TwoFactorBlocked, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
                notifier.LockNotice(EmailKind.SecondFactorLocked, user.Email, key);
            }

            return Result<Accepted>.Fail(ErrorCatalog.Get(ErrorCodes.MfaCodeInvalid));
        }

        await lockouts.ClearAsync([key], cancellationToken).ConfigureAwait(false);
        if (accepted.Kind == SecondFactorKind.Recovery)
        {
            await events.WriteAsync(AuthEventKinds.RecoveryCodeUsed, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
            notifier.Notice(EmailKind.RecoveryCodeUsed, user.Email);
        }

        return Result<Accepted>.Ok(accepted);
    }

    private async Task<Accepted?> TryAcceptAsync(AppUser user, string? code, bool enrolling, CancellationToken cancellationToken)
    {
        if (Totp.TryNormalize(code, out var digits))
        {
            var record = await store.GetAsync(user.Id, cancellationToken).ConfigureAwait(false);
            if (record?.ProtectedKey is null)
            {
                return null;
            }

            byte[] secret;
            try
            {
                secret = ProtectorFor(user.Id).Unprotect(Base64Url.DecodeFromChars(record.ProtectedKey));
            }
#pragma warning disable CA1031 // chave ilegível (outro ambiente, adulterada): falha fechada, sem detalhe
            catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
#pragma warning restore CA1031
            {
                logger.LogWarning("Chave TOTP ilegível ({ExceptionType}).", ex.GetType().Name);
                return null;
            }

            var step = Totp.Verify(secret, digits, time.GetUtcNow(), enrolling ? null : record.LastStep, options.Value.TwoFactor.Tolerance);
            CryptographicOperations.ZeroMemory(secret);
            if (step is { } accepted && await store.TryAdvanceStepAsync(user.Id, accepted, cancellationToken).ConfigureAwait(false))
            {
                return new Accepted(SecondFactorKind.Totp, accepted);
            }

            return null;
        }

        if (!enrolling && RecoveryCodes.Normalize(code) is { } recovery
            && await store.TryConsumeRecoveryAsync(user.Id, identifiers.HashRecoveryCode(user.Id, recovery), cancellationToken).ConfigureAwait(false))
        {
            return new Accepted(SecondFactorKind.Recovery, 0);
        }

        return null;
    }

    private byte[] HashCode(Guid userId, string code) =>
        identifiers.HashRecoveryCode(userId, RecoveryCodes.Normalize(code) ?? throw new InvalidOperationException("Código de recuperação inválido."));
}
