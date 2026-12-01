using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Application.Platform;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace Catalog.Infrastructure.Platform;

/// <summary>
/// Pedido de grant do operador (ADR b): valida a entrada, chama <c>app.request_grant</c> (única porta de criação) e AVISA os owners do tenant por e-mail
/// (assíncrono, sem espera). Emergência (só leitura, até 1 h, já vale) gera também alerta interno no log (ids opacos, sem dado pessoal).
/// </summary>
public sealed class PlatformGrantService(
    IPlatformGrantStore store,
    UserManager<AppUser> users,
    SecurityNotifier notifier,
    Microsoft.Extensions.Options.IOptions<Catalog.Application.Auth.AuthOptions> options,
    ILogger<PlatformGrantService> logger)
{
    public const int MaxReasonLength = 500;

    public async Task<Result<GrantView>> RequestAsync(Guid operatorId, string? tenantSlug, string? scope, string? reason, int? minutes, bool emergency, CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(tenantSlug) || tenantSlug.Length > 100)
        {
            fields["tenantSlug"] = ["Informe o identificador da loja."];
        }

        if (!GrantScopes.IsValid(scope))
        {
            fields["scope"] = ["Use read ou write."];
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Length > MaxReasonLength)
        {
            fields["reason"] = [$"Informe o motivo (até {MaxReasonLength} caracteres)."];
        }

        var max = emergency ? 60 : 240;
        if (minutes is not (> 0) || minutes > max)
        {
            fields["minutes"] = [$"Informe de 1 a {max} minutos."];
        }

        if (emergency && scope != GrantScopes.Read)
        {
            fields["scope"] = ["Emergência é só leitura."];
        }

        if (fields.Count > 0)
        {
            return Result<GrantView>.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields));
        }

        var platform = options.Value.Platform;
        var limits = new EmergencyLimits((int)platform.EmergencyCooldown.TotalMinutes, platform.EmergencyPerOperatorPerDay, platform.EmergencyPerTenantPerDay);
        var result = await store.RequestAsync(operatorId, tenantSlug!.Trim(), scope!, reason!.Trim(), minutes!.Value, emergency, limits, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return result;
        }

        var grant = result.Value;
        if (emergency)
        {
            logger.LogWarning("ALERTA: acesso de emergência de operador (tenant {TenantId}, grant {GrantId}, até {ExpiresAt}).", grant.TenantId, grant.Id, grant.ExpiresAt);
        }

        foreach (var ownerId in await store.OwnerIdsAsync(operatorId, grant.TenantId, cancellationToken).ConfigureAwait(false))
        {
            var owner = await users.FindByIdAsync(ownerId.ToString()).ConfigureAwait(false);
            notifier.Notice(emergency ? EmailKind.GrantEmergency : EmailKind.GrantRequested, owner?.Email);
        }

        return result;
    }
}
