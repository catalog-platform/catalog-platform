using System.Globalization;
using System.Security.Claims;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Application.Platform;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Identity;
using Catalog.Infrastructure.Platform;
using Microsoft.AspNetCore.Identity;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Plataforma (ADR-0003 b, S5b). <b>Operador</b>: <c>/api/v1/platform/*</c> (só <c>platform_role=operator</c>; ação de plataforma exige o 2º fator
/// recente). <b>Owner</b>: <c>/api/v1/tenant/grants</c> (permissão <c>grants.manage</c>, só do próprio tenant). Ser owner de um tenant NÃO concede
/// nada de plataforma e nenhuma rota cria ou promove operador. O <c>tenantSlug</c> do pedido é público e só NOMEIA o alvo: quem decide é o grant.
/// </summary>
public static class PlatformEndpoints
{
    public const string OperatorPolicy = "platform.operator";
    public const string Prefix = "/api/v1/platform";
    public const string TenantGrantsPrefix = "/api/v1/tenant/grants";

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var platform = app.NewVersionedApi("Plataforma")
            .MapGroup(Prefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Plataforma")
            .RequireAuthorization(OperatorPolicy);

        platform.MapPost("/mfa/verify", VerifyMfa)
            .WithName("VerifyPlatformMfa")
            .WithSummary("Renova o 2º fator RECENTE do operador (mfa_at_utc = agora) com um código TOTP ou de recuperação.")
            .WithDescription("Ação de plataforma exige o 2º fator de até 10 min. Mesmo lockout do 2º fator (5 erros, 15 min).")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/grants", RequestGrant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("RequestPlatformGrant")
            .WithSummary("Pede acesso a um tenant (só app.request_grant). Normal: fica requested até o owner aceitar. Emergência: só leitura, até 60 min, já vale e avisa o owner.")
            .Produces<GrantResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapGet("/grants", ListGrants)
            .RequireRecentMfa()
            .WithName("ListPlatformGrants")
            .WithSummary("Os PRÓPRIOS grants do operador.")
            .Produces<GrantListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType);

        platform.MapPost("/grants/{id}/cancel", CancelGrant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("CancelPlatformGrant")
            .WithSummary("Cancela o PRÓPRIO pedido ainda não aceito (app.cancel_grant). Qualquer outro caso: 404.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        platform.MapPost("/grants/{id}/activate", ActivateGrant)
            .RequireRecentMfa()
            .LimitMutations()
            .WithName("ActivatePlatformGrant")
            .WithSummary("Passa a operar no tenant do grant (só aprovado, dentro da janela, do próprio operador). O grant é revalidado A CADA requisição, sem cache.")
            .Produces<GrantResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        var owner = app.NewVersionedApi("Tenant")
            .MapGroup(TenantGrantsPrefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Tenant");

        owner.MapGet("/", ListTenantGrants)
            .RequireTenantPermission(Permissions.GrantsManage)
            .WithName("ListTenantGrants")
            .WithSummary("Grants de operador do tenant ativo (só owner).")
            .Produces<GrantListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType);

        owner.MapPost("/{id}/approve", ApproveGrant)
            .RequireTenantPermission(Permissions.GrantsManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("ApproveTenantGrant")
            .WithSummary("Aceita um pedido de grant do próprio tenant (só owner, com reautenticação recente). Emergência e pedido vencido: 404.")
            .Produces<GrantResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        owner.MapPost("/{id}/revoke", RevokeGrant)
            .RequireTenantPermission(Permissions.GrantsManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("RevokeTenantGrant")
            .WithSummary("Revoga um grant (pedido ou aprovado, inclusive emergência). Vale na PRÓXIMA requisição do operador (sem cache).")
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

    private static async Task<IResult> VerifyMfa(
        HttpContext http, MfaCodeBody? body, UserManager<AppUser> users, MfaService mfa, SessionService sessions, AuthAbuseLimiter limiter, ClientOrigin origin, CancellationToken cancellationToken)
    {
        var from = origin.Of(http);
        if (!limiter.TryAcquireTwoFactor(from, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthRateLimited));
        }

        if (string.IsNullOrWhiteSpace(body?.Code))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["code"] = ["Informe o código."] }));
        }

        if (await users.GetUserAsync(http.User).ConfigureAwait(false) is not { } user)
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));
        }

        var verified = await mfa.VerifySecondFactorAsync(user, body.Code, from, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        if (!verified.IsSuccess)
        {
            return new ProblemResult(verified.Error!);
        }

        await sessions.RefreshAfterSecurityChangeAsync(http, mfaVerifiedNow: true).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> RequestGrant(HttpContext http, GrantRequestBody? body, PlatformGrantService grants, CancellationToken cancellationToken)
    {
        var result = await grants.RequestAsync(UserId(http.User), body?.TenantSlug, body?.Scope, body?.Reason, body?.Minutes, body?.Emergency ?? false, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(grant => TypedResults.Created($"{Prefix}/grants/{grant.Id}", GrantResponse.From(grant)));
    }

    private static async Task<IResult> ListGrants(HttpContext http, IPlatformGrantStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(new GrantListResponse([.. (await store.ListOwnAsync(UserId(http.User), cancellationToken).ConfigureAwait(false)).Select(GrantResponse.From)]));

    private static async Task<IResult> CancelGrant(HttpContext http, string id, IPlatformGrantStore store, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var grantId))
        {
            return BadId();
        }

        return await store.CancelAsync(UserId(http.User), grantId, cancellationToken).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : new ProblemResult(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
    }

    private static async Task<IResult> ActivateGrant(HttpContext http, string id, IPlatformGrantStore store, SessionService sessions, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var grantId))
        {
            return BadId();
        }

        var userId = UserId(http.User);
        var now = time.GetUtcNow();
        var access = await store.LoadForAccessAsync(userId, grantId, cancellationToken).ConfigureAwait(false);
        if (access is null || !access.IsUsable(now))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.TenantNotFound)); // inexistente, de outro, só pedido, revogado ou vencido: o MESMO 404
        }

        var activated = await sessions.ActivateGrantAsync(http, access.TenantId, grantId).ConfigureAwait(false);
        if (!activated.IsSuccess)
        {
            return new ProblemResult(activated.Error!);
        }

        // Por id: o teto de 100 da listagem não pode virar 500 depois de o ticket já ter sido reemitido.
        var own = await store.GetOwnAsync(userId, grantId, cancellationToken).ConfigureAwait(false);
        return own is null ? new ProblemResult(ErrorCatalog.Get(ErrorCodes.TenantNotFound)) : TypedResults.Ok(GrantResponse.From(own));
    }

    private static async Task<IResult> ListTenantGrants(ITenantGrantStore store, CancellationToken cancellationToken) =>
        TypedResults.Ok(new GrantListResponse([.. (await store.ListAsync(cancellationToken).ConfigureAwait(false)).Select(GrantResponse.From)]));

    private static async Task<IResult> ApproveGrant(HttpContext http, string id, ITenantGrantStore store, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var grantId))
        {
            return BadId();
        }

        var result = await store.ApproveAsync(grantId, time.GetUtcNow(), http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(grant => TypedResults.Ok(GrantResponse.From(grant)));
    }

    private static async Task<IResult> RevokeGrant(HttpContext http, string id, ITenantGrantStore store, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var grantId))
        {
            return BadId();
        }

        return (await store.RevokeAsync(grantId, http.TraceIdentifier, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    /// <summary>Pedido de grant. <c>tenantSlug</c> só nomeia o alvo (público); não define escopo de acesso. Sem papel nem id de usuário.</summary>
    public sealed record GrantRequestBody(string? TenantSlug, string? Scope, string? Reason, int? Minutes, bool? Emergency);

    public sealed record MfaCodeBody(string? Code);

    public sealed record GrantResponse(Guid Id, string TenantSlug, string Scope, string Status, bool Emergency, string Reason, DateTimeOffset StartsAt, DateTimeOffset ExpiresAt)
    {
        public static GrantResponse From(GrantView grant) =>
            new(grant.Id, grant.TenantSlug, grant.Scope, grant.Status, grant.Emergency, grant.Reason, grant.StartsAt, grant.ExpiresAt);
    }

    public sealed record GrantListResponse(IReadOnlyList<GrantResponse> Items);
}
