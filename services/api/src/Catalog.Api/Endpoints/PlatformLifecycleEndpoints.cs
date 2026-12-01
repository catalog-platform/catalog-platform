using System.Security.Claims;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Errors;
using Catalog.Application.Platform;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Platform;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Ciclo de vida do tenant e domínios (ADR-0003 b/c, S5c; T1, T7, T8, T21). <b>Operador</b> (<c>/api/v1/platform/*</c>, 2º fator recente, limite de
/// mutações): criar, listar, suspender e reativar tenant; convidar o PRIMEIRO owner; registrar, verificar e remover domínio. <b>Owner</b>
/// (<c>/api/v1/tenant/domains</c>, permissão <c>domains.manage</c> + reautenticação): pede e cancela domínio do PRÓPRIO tenant, mas NUNCA verifica.
/// Toda escrita passa por função definer (catalog_app não escreve em <c>tenant</c>/<c>tenant_domain</c>) e deixa linha de auditoria; o NOTIFY sai dos
/// triggers na mesma transação. Nenhum corpo carrega <c>tenantId</c> ou papel: o tenant do owner vem do contexto.
/// </summary>
public static class PlatformLifecycleEndpoints
{
    public const string TenantDomainsPrefix = "/api/v1/tenant/domains";

    public static IEndpointRouteBuilder MapPlatformLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var platform = app.NewVersionedApi("Plataforma")
            .MapGroup(PlatformEndpoints.Prefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Plataforma")
            .RequireAuthorization(PlatformEndpoints.OperatorPolicy);

        platform.MapGet("/tenants", ListTenants)
            .RequireRecentMfa()
            .WithName("ListPlatformTenants")
            .WithSummary("Lista os tenants (até 200, mais novos primeiro). Só operador com 2º fator recente.")
            .Produces<TenantListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType);

        platform.MapPost("/tenants", CreateTenant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("CreatePlatformTenant")
            .WithSummary("Cria um tenant (app.create_tenant; platform_audit_log). Slug repetido: 409 CONFLICT.")
            .Produces<TenantResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/tenants/{id}/suspend", SuspendTenant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("SuspendPlatformTenant")
            .WithSummary("Suspende o tenant (active -> suspended). O host passa a dar 404 e os membros perdem o acesso (NOTIFY na mesma transação).")
            .Produces<TenantResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/tenants/{id}/reactivate", ReactivateTenant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("ReactivatePlatformTenant")
            .WithSummary("Reativa o tenant (suspended -> active).")
            .Produces<TenantResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/tenants/{id}/owner-invitations", InviteFirstOwner)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("InviteFirstTenantOwner")
            .WithSummary("Convida o PRIMEIRO owner por e-mail (tenant ativo e sem owner; até 3 pendentes). O link vai só por e-mail; a resposta não traz o token.")
            .Produces<OwnerInvitationResponse>(StatusCodes.Status202Accepted)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapGet("/tenants/{id}/domains", ListTenantDomains)
            .RequireRecentMfa()
            .WithName("ListPlatformTenantDomains")
            .WithSummary("Domínios do tenant (inclusive removidos).")
            .Produces<DomainListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType);

        platform.MapPost("/tenants/{id}/domains", RegisterDomain)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("RegisterPlatformDomain")
            .WithSummary("Registra um domínio (pending, 7 dias). Devolve o TXT a publicar; o token só aparece nesta resposta. Hostname duplicado: 409.")
            .Produces<DomainRegistrationResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/domains/{id}/verify", VerifyDomain)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("VerifyPlatformDomain")
            .WithSummary("Verifica o domínio com o token visto no DNS (só operador). Token errado e prazo vencido: a mesma 422 DOMAIN_VERIFICATION_FAILED.")
            .Produces<DomainResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/domains/{id}/remove", RemoveDomain)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("RemovePlatformDomain")
            .WithSummary("Remove o domínio (libera o hostname; o host deixa de resolver).")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        var owner = app.NewVersionedApi("Tenant")
            .MapGroup(TenantDomainsPrefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Tenant");

        owner.MapGet("/", ListOwnDomains)
            .RequireTenantPermission(Permissions.DomainsManage)
            .WithName("ListTenantDomains")
            .WithSummary("Domínios do tenant ativo (só owner; sem os removidos e sem token).")
            .Produces<DomainListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType);

        owner.MapPost("/", RequestDomain)
            .RequireTenantPermission(Permissions.DomainsManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("RequestTenantDomain")
            .WithSummary("Owner pede um domínio para o PRÓPRIO tenant (pending, 7 dias, até 5 pendentes). Só o operador verifica.")
            .Produces<DomainRegistrationResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        owner.MapPost("/{id}/cancel", CancelOwnDomain)
            .RequireTenantPermission(Permissions.DomainsManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("CancelTenantDomain")
            .WithSummary("Owner cancela um pedido de domínio ainda pending do PRÓPRIO tenant. Qualquer outro caso: 404.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        return app;
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static ProblemResult BadId() =>
        new(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["id"] = ["Identificador inválido."] }));

    private static async Task<IResult> ListTenants(HttpContext http, TenantLifecycleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(new TenantListResponse([.. (await service.ListAsync(UserId(http.User), cancellationToken).ConfigureAwait(false)).Select(TenantResponse.From)]));

    private static async Task<IResult> CreateTenant(HttpContext http, CreateTenantBody? body, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(UserId(http.User), body?.Slug, body?.DisplayName, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(tenant => TypedResults.Created($"{PlatformEndpoints.Prefix}/tenants/{tenant.Id}", TenantResponse.From(tenant)));
    }

    private static Task<IResult> SuspendTenant(HttpContext http, string id, TenantLifecycleService service, CancellationToken cancellationToken) =>
        SetSuspended(http, id, true, service, cancellationToken);

    private static Task<IResult> ReactivateTenant(HttpContext http, string id, TenantLifecycleService service, CancellationToken cancellationToken) =>
        SetSuspended(http, id, false, service, cancellationToken);

    private static async Task<IResult> SetSuspended(HttpContext http, string id, bool suspend, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var tenantId))
        {
            return BadId();
        }

        var result = await service.SetSuspendedAsync(UserId(http.User), tenantId, suspend, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(tenant => TypedResults.Ok(TenantResponse.From(tenant)));
    }

    private static async Task<IResult> InviteFirstOwner(HttpContext http, string id, OwnerInvitationBody? body, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var tenantId))
        {
            return BadId();
        }

        var result = await service.InviteFirstOwnerAsync(UserId(http.User), tenantId, body?.Email, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(invitationId => TypedResults.Accepted((string?)null, new OwnerInvitationResponse(invitationId)));
    }

    private static async Task<IResult> ListTenantDomains(HttpContext http, string id, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var tenantId))
        {
            return BadId();
        }

        return TypedResults.Ok(new DomainListResponse([.. (await service.ListDomainsAsync(UserId(http.User), tenantId, cancellationToken).ConfigureAwait(false)).Select(DomainResponse.From)]));
    }

    private static async Task<IResult> RegisterDomain(HttpContext http, string id, DomainBody? body, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var tenantId))
        {
            return BadId();
        }

        var result = await service.RegisterDomainAsync(UserId(http.User), tenantId, body?.Hostname, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(registration => TypedResults.Created($"{PlatformEndpoints.Prefix}/domains/{registration.Domain.Id}", DomainRegistrationResponse.From(registration)));
    }

    private static async Task<IResult> VerifyDomain(HttpContext http, string id, VerifyDomainBody? body, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var domainId))
        {
            return BadId();
        }

        var result = await service.VerifyDomainAsync(UserId(http.User), domainId, body?.Token, body?.Primary ?? false, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(domain => TypedResults.Ok(DomainResponse.From(domain)));
    }

    private static async Task<IResult> RemoveDomain(HttpContext http, string id, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var domainId))
        {
            return BadId();
        }

        return (await service.RemoveDomainAsync(UserId(http.User), domainId, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ListOwnDomains(TenantLifecycleService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(new DomainListResponse([.. (await service.ListOwnDomainsAsync(cancellationToken).ConfigureAwait(false)).Select(DomainResponse.From)]));

    private static async Task<IResult> RequestDomain(DomainBody? body, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        var result = await service.RequestDomainAsync(body?.Hostname, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(registration => TypedResults.Created($"{TenantDomainsPrefix}/{registration.Domain.Id}", DomainRegistrationResponse.From(registration)));
    }

    private static async Task<IResult> CancelOwnDomain(string id, TenantLifecycleService service, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var domainId))
        {
            return BadId();
        }

        return (await service.CancelOwnDomainAsync(domainId, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    public sealed record CreateTenantBody(string? Slug, string? DisplayName);

    public sealed record OwnerInvitationBody(string? Email);

    public sealed record DomainBody(string? Hostname);

    public sealed record VerifyDomainBody(string? Token, bool? Primary);

    public sealed record OwnerInvitationResponse(Guid InvitationId);

    public sealed record TenantResponse(Guid Id, string Slug, string DisplayName, string Status, DateTimeOffset CreatedAt)
    {
        public static TenantResponse From(TenantView tenant) => new(tenant.Id, tenant.Slug, tenant.DisplayName, tenant.Status, tenant.CreatedAt);
    }

    public sealed record TenantListResponse(IReadOnlyList<TenantResponse> Items);

    public sealed record DomainResponse(Guid Id, string Hostname, string Status, bool IsPrimary, DateTimeOffset? ExpiresAt, DateTimeOffset? VerifiedAt)
    {
        public static DomainResponse From(DomainView domain) => new(domain.Id, domain.Hostname, domain.Status, domain.IsPrimary, domain.ExpiresAt, domain.VerifiedAt);
    }

    public sealed record DomainListResponse(IReadOnlyList<DomainResponse> Items);

    /// <summary>Resposta do registro/pedido: o <c>txtValue</c> (token) NÃO é recuperável depois; perdeu, remova e peça de novo.</summary>
    public sealed record DomainRegistrationResponse(Guid Id, string Hostname, string Status, DateTimeOffset? ExpiresAt, string TxtName, string TxtValue)
    {
        public static DomainRegistrationResponse From(DomainRegistration registration) =>
            new(registration.Domain.Id, registration.Domain.Hostname, registration.Domain.Status, registration.Domain.ExpiresAt, registration.TxtName, registration.TxtValue);
    }
}
