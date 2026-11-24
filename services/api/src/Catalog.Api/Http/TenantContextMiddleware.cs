using System.Security.Claims;
using Catalog.Application.Errors;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;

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
    public async Task InvokeAsync(HttpContext context, MembershipCache cache, ITenantContextAccessor accessor)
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
