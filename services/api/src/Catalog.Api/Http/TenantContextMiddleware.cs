using System.Security.Claims;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Application.Platform;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>Marca o endpoint como "de tenant": exige contexto de tenant autenticado (middleware) e uma PERMISSÃO (política).</summary>
public sealed class TenantScopedMetadata
{
}

public static class TenantEndpointConventions
{
    /// <summary>
    /// Todo endpoint de tenant declara a permissão que exige. O tenant nunca é parâmetro: vem do contexto autenticado.
    /// (teste varre todos os endpoints sob <c>/api/v1/tenant</c> e falha se algum não tiver a marca e a política de permissão)
    /// </summary>
    public static TBuilder RequireTenantPermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(permission);
        return builder.WithMetadata(new TenantScopedMetadata()).RequireAuthorization(permission);
    }
}

/// <summary>
/// Monta o <see cref="AuthenticatedTenant"/> da requisição (ADR-0003 b). O tenant vem SÓ do claim <c>active_tenant</c> do ticket (gravado
/// pelo servidor), o usuário do ticket e o PAPEL da membership no banco (cache ≤ 60 s, purgado por NOTIFY). <c>X-Tenant-Id</c>, query,
/// rota e corpo nunca são lidos aqui. Sem tenant ativo, membership desativada, tenant suspenso ou membership de outro tenant: o MESMO
/// <c>404 TENANT_NOT_FOUND</c> (sem oráculo). Requisição anônima segue para a autorização, que responde 401.
/// </summary>
public sealed class TenantContextMiddleware(RequestDelegate next)
{
    private async Task InvokePlatformAsync(
        HttpContext context,
        ITenantContextAccessor accessor,
        IPlatformGrantStore grants,
        IOperatorAccessAuditor auditor,
        TimeProvider time,
        AuthOptions options,
        Guid userId,
        Guid tenantId,
        Guid grantId)
    {
        // 1) Só PlatformOperator (claim fresco a cada reemissão do ticket) e com o 2º fator RECENTE (ADR b, aceite S5b): ação de plataforma.
        if (!SessionClaims.IsOperator(context.User))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.TenantNotFound)).ConfigureAwait(false);
            return;
        }

        var now = time.GetUtcNow();
        if (!MfaRecentFilter.IsRecent(context.User, now, options.Platform.MfaRecent))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.AuthMfaRequired)).ConfigureAwait(false);
            return;
        }

        // 2) O grant é relido POR CHAVE PRIMÁRIA a cada requisição, SEM cache: revogação/expiração valem na próxima. Só vale `approved`,
        //    dentro da janela, do PRÓPRIO operador, do tenant do claim e com o tenant ativo. Qualquer outra coisa = o mesmo 404.
        var grant = await grants.LoadForAccessAsync(userId, grantId, context.RequestAborted).ConfigureAwait(false);
        if (grant is null || grant.TenantId != tenantId || !grant.IsUsable(now))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.TenantNotFound)).ConfigureAwait(false);
            return;
        }

        // 3) AUDITORIA ANTES DO DADO, em transação própria já confirmada. Falhou = negado (fail-closed; a leitura READ ONLY não a bloqueia).
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? context.Request.Path.Value ?? string.Empty;
        if (!await auditor.RecordAsync(tenantId, userId, grantId, grant.Scope, route, context.TraceIdentifier, context.RequestAborted).ConfigureAwait(false))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.ServiceUnavailable)).ConfigureAwait(false);
            return;
        }

        accessor.Assign(new AuthenticatedTenant(
            tenantId, userId, grant.Scope == GrantScopes.Write ? TenantRoles.PlatformWrite : TenantRoles.PlatformRead, grantId, grant.Scope));
        context.Items[Catalog.Api.Observability.RequestContextEnricher.TenantIdItem] = tenantId;
        context.Items[Catalog.Api.Observability.RequestContextEnricher.UserIdItem] = userId;
        await next(context).ConfigureAwait(false);
    }

    public async Task InvokeAsync(
        HttpContext context,
        MembershipCache cache,
        ITenantContextAccessor accessor,
        IPlatformGrantStore grants,
        IOperatorAccessAuditor auditor,
        TimeProvider time,
        IOptions<AuthOptions> options)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.GetEndpoint()?.Metadata.GetMetadata<TenantScopedMetadata>() is null || context.User.Identity?.IsAuthenticated != true)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var tenantId = SessionClaims.ReadActiveTenant(context.User);
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || tenantId is null)
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.TenantNotFound)).ConfigureAwait(false);
            return;
        }

        // ACESSO DE OPERADOR POR GRANT (PlatformContext, S5b): nunca pelo papel de membership, nunca com cache.
        if (SessionClaims.ReadGrantId(context.User) is { } grantId)
        {
            await InvokePlatformAsync(context, accessor, grants, auditor, time, options.Value, userId, tenantId.Value, grantId).ConfigureAwait(false);
            return;
        }

        var decision = await cache.GetAsync(tenantId.Value, userId, context.RequestAborted).ConfigureAwait(false);
        if (!decision.Active || !TenantRoles.IsValid(decision.Role))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.TenantNotFound)).ConfigureAwait(false);
            return;
        }

        accessor.Assign(new AuthenticatedTenant(tenantId.Value, userId, decision.Role!));
        // ids opacos (não pessoais) para os logs: lidos pelo RequestContextEnricher
        context.Items[Catalog.Api.Observability.RequestContextEnricher.TenantIdItem] = tenantId.Value;
        context.Items[Catalog.Api.Observability.RequestContextEnricher.UserIdItem] = userId;
        await next(context).ConfigureAwait(false);
    }
}

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>Autoriza pela PERMISSÃO do papel da membership (tabela estática <see cref="RolePermissions"/>), nunca por nome de papel.</summary>
public sealed class PermissionHandler(ITenantContextAccessor accessor) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        if (accessor.Current?.Can(requirement.Permission) == true)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
