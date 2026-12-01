using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Redefinição de senha (ADR a, B4). SOLICITAÇÃO: o mesmo caminho para e-mail existente e inexistente (uma consulta de usuário, uma geração
/// de token, um <c>auth_event</c>), resposta igual, e o envio do e-mail é ASSÍNCRONO (fila): a resposta nunca espera o envio. O link usa a
/// URL base da CONFIGURAÇÃO, nunca o <c>Host</c> da requisição. CONFIRMAÇÃO: token único (atrelado ao stamp), 30 min, erro único; a
/// troca rotaciona o SecurityStamp (derruba as sessões) e NÃO confirma o e-mail.
/// </summary>
public sealed class PasswordResetService(
    UserManager<AppUser> users,
    DummyCredential dummy,
    IdentifierHasher identifiers,
    AuthAbuseLimiter limiter,
    SecurityNotifier notifier,
    ILockoutStore lockouts,
    IAuthEventWriter events,
    PasswordHashGate gate,
    IOptions<AuthOptions> options)
{
    public async Task RequestAsync(string? email, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        var normalized = EmailNormalizer.Normalize(email);
        var identifier = identifiers.Hash(normalized);
        var user = await users.FindByEmailAsync(normalized).ConfigureAwait(false);
        var eligible = user is { EmailConfirmed: true, IsActive: true };

        // Sempre gera um token (de mentira para quem não existe): mesmo trabalho. O limite por identificador só é consumido por pedidos que
        // GERARIAM envio (conta real, confirmada e ativa): pedidos para e-mails inexistentes não gastam a cota de ninguém. A resposta HTTP
        // não depende disso (o limitador é em memória, sem consulta), então não há oráculo.
        var allowed = !eligible || limiter.TryAcquireResetIdentifier(Convert.ToHexString(identifier));
        var token = await users.GeneratePasswordResetTokenAsync(eligible ? user! : dummy.User).ConfigureAwait(false);

        if (eligible && allowed)
        {
            var baseUrl = options.Value.Reset.BaseUrl.TrimEnd('/');
            // Fragmento (#): não vai ao servidor, nem a logs de proxy, nem ao cabeçalho Referer.
            notifier.ResetLink(user!.Email!, $"{baseUrl}/redefinir-senha#uid={user.Id:N}&token={token}");
        }

        // Só o identificador (HMAC) e a origem; sem usuário: o evento é igual para quem existe e quem não existe.
        await events.WriteAsync(AuthEventKinds.PasswordResetRequested, null, identifier, origin, traceId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result> ConfirmAsync(Guid? userId, string? token, string? newPassword, string? origin, string? traceId, CancellationToken cancellationToken)
    {
        var user = userId is { } id && id != Guid.Empty ? await users.FindByIdAsync(id.ToString()).ConfigureAwait(false) : null;
        if (user is not { EmailConfirmed: true, IsActive: true } || string.IsNullOrEmpty(token))
        {
            await events.WriteAsync(AuthEventKinds.PasswordResetFailed, null, null, origin, traceId, cancellationToken).ConfigureAwait(false);
            return Result.Fail(ErrorCatalog.Get(ErrorCodes.PasswordResetInvalid));
        }

        using var lease = await gate.TryEnterAsync(cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return Result.Fail(ErrorCatalog.Get(ErrorCodes.ServiceUnavailable));
        }

        var reset = await users.ResetPasswordAsync(user, token, newPassword ?? string.Empty).ConfigureAwait(false);
        if (!reset.Succeeded)
        {
            // Token inválido/expirado/usado/adulterado: erro único. Política de senha só é avaliada com o token VÁLIDO (sem oráculo).
            var policy = reset.Errors.Where(e => e.Code == "PasswordPolicy").Select(e => e.Description).ToArray();
            await events.WriteAsync(AuthEventKinds.PasswordResetFailed, user.Id, null, origin, traceId, cancellationToken).ConfigureAwait(false);
            return policy.Length > 0
                ? Result.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["newPassword"] = policy }))
                : Result.Fail(ErrorCatalog.Get(ErrorCodes.PasswordResetInvalid));
        }

        // Provou a caixa de entrada: zera os bloqueios de senha da conta (mas NÃO confirma e-mail nem ativa conta).
        var normalized = user.NormalizedEmail ?? EmailNormalizer.Normalize(user.Email);
        await lockouts.ClearAsync([identifiers.Hash(normalized), identifiers.HashPair(normalized, string.IsNullOrEmpty(origin) ? "unknown" : origin)], cancellationToken).ConfigureAwait(false);
        await events.WriteAsync(AuthEventKinds.PasswordResetCompleted, user.Id, identifiers.Hash(normalized), origin, traceId, cancellationToken).ConfigureAwait(false);
        notifier.Notice(EmailKind.PasswordChanged, user.Email);
        return Result.Ok();
    }
}
