using System.Globalization;
using System.Security.Claims;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Sessão por cookie (ADR-0003 a). Mutações (inclusive o login) exigem origem permitida e <c>X-XSRF-TOKEN</c> (CsrfMiddleware).
/// Toda recusa de credencial responde o mesmo <c>AUTH_INVALID_CREDENTIALS</c>.
/// </summary>
public static class SessionEndpoints
{
    public const string Prefix = "/api/v1/session";

    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.NewVersionedApi("Sessão")
            .MapGroup(Prefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Sessão");

        group.MapGet("/csrf", Csrf)
            .WithName("GetCsrfToken")
            .WithSummary("Emite o token antiforgery (cookie __Host-cat.csrf + valor para X-XSRF-TOKEN).")
            .WithDescription("Anônimo. Chame antes do login e depois de qualquer login ou logout (o token é atrelado à identidade).")
            .Produces<CsrfResponse>(StatusCodes.Status200OK);

        group.MapPost("/login", Login)
            .WithName("Login")
            .WithSummary("Autentica com e-mail e senha e abre a sessão (cookie __Host-cat.sid).")
            .WithDescription("Recusa de credencial, conta inexistente, bloqueada ou e-mail não confirmado devolvem a MESMA resposta 401 AUTH_INVALID_CREDENTIALS. "
                + "Com 2º fator ativo devolve 401 AUTH_MFA_REQUIRED e o cookie __Host-cat.2fa (5 min).")
            .Produces<LoginResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        group.MapPost("/two-factor", TwoFactor)
            .WithName("CompleteTwoFactor")
            .WithSummary("Completa o login com o 2º fator (código TOTP ou de recuperação) usando o cookie __Host-cat.2fa.")
            .WithDescription("Emite a sessão COM mfa_at_utc e apaga o cookie intermediário. Erro único 401 MFA_CODE_INVALID (errado, reusado no mesmo passo "
                + "ou bloqueado); 5 erros bloqueiam o 2º fator por 15 min, independente do lockout de senha.")
            .Produces<LoginResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        group.MapPost("/reauth", Reauth)
            .RequireAuthorization()
            .WithName("Reauthenticate")
            .WithSummary("Reautentica por senha (5 min) para ação sensível (mudar papel, remover membro, cadastrar 2º fator).")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable, ProblemResult.ContentType);

        group.MapPost("/logout", Logout)
            .WithName("Logout")
            .WithSummary("Apaga o cookie de sessão. Não invalida um ticket já copiado (ADR B3 [A]).")
            .Produces<CsrfResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType);

        group.MapPost("/logout-all", LogoutAll)
            .RequireAuthorization()
            .WithName("LogoutAll")
            .WithSummary("Sair de todos os dispositivos: rotaciona o SecurityStamp (tickets antigos caem em até 2 min).")
            .Produces<CsrfResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType);

        group.MapGet("/", Current)
            .RequireAuthorization()
            .WithName("GetSession")
            .WithSummary("Dados mínimos da sessão atual.")
            .Produces<SessionResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType);

        group.MapGet("/tenants", Tenants)
            .RequireAuthorization()
            .WithName("ListSessionTenants")
            .WithSummary("Tenants onde o usuário da sessão é membro ativo (só os PRÓPRIOS).")
            .WithDescription("Use com POST /api/v1/session/tenant quando o usuário tem mais de uma membership.")
            .Produces<SessionTenantsResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType);

        group.MapPost("/tenant", SelectTenant)
            .RequireAuthorization()
            .WithName("SelectTenant")
            .WithSummary("Seleciona o tenant ativo da sessão (reemite o cookie com o claim active_tenant).")
            .WithDescription("O corpo traz um id SÓ para ser validado contra as memberships ativas do usuário. Sem membership ativa o resultado é "
                + "404 TENANT_NOT_FOUND, idêntico ao de um tenant inexistente. A expiração absoluta da sessão não reinicia.")
            .Produces<SessionTenantResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType);

        return app;
    }

    private static async Task<IResult> Tenants(ClaimsPrincipal user, IUserTenantDirectory directory, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));
        }

        var tenants = await directory.ListActiveAsync(userId, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new SessionTenantsResponse([.. tenants.Select(t => new SessionTenantResponse(t.TenantId, t.Slug, t.DisplayName, t.Role))]));
    }

    private static async Task<IResult> SelectTenant(
        HttpContext http,
        SelectTenantRequest? request,
        IUserTenantDirectory directory,
        SessionService sessions,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));
        }

        if (request?.TenantId is not { } tenantId)
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["tenantId"] = ["Informe o tenant."] }));
        }

        // Uma consulta só, igual para "não é membro" e "não existe" (Guid.Empty inclusive): 404 sem oráculo.
        var found = await directory.FindActiveAsync(userId, tenantId, cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
        }

        var switched = await sessions.SelectTenantAsync(http, found.TenantId, cancellationToken).ConfigureAwait(false);
        return switched.IsSuccess
            ? TypedResults.Ok(new SessionTenantResponse(found.TenantId, found.Slug, found.DisplayName, found.Role))
            : new ProblemResult(switched.Error!);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.Ok<CsrfResponse> Csrf(HttpContext http, IAntiforgery antiforgery) =>
        TypedResults.Ok(new CsrfResponse(antiforgery.GetAndStoreTokens(http).RequestToken!));

    private static async Task<IResult> Login(
        HttpContext http,
        LoginRequest? request,
        SessionService sessions,
        LoginRateLimiter limiter,
        IAuthEventWriter authEvents,
        ClientOrigin origin,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        var from = origin.Of(http);
        if (!limiter.TryAcquire(from, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            if (limiter.TryAcquireAudit(from))
            {
                // Sem e-mail nem identificador: só o IP e o momento (uma linha por origem por minuto).
                await authEvents.WriteAsync(AuthEventKinds.LoginRateLimited, null, null, from, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
            }

            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthRateLimited));
        }

        var fields = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request?.Email))
        {
            fields["email"] = ["Informe o e-mail."];
        }

        if (string.IsNullOrEmpty(request?.Password))
        {
            fields["password"] = ["Informe a senha."];
        }

        if (fields.Count > 0)
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields));
        }

        var result = await sessions.LoginAsync(http, request!.Email, request.Password, from, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new ProblemResult(result.Error!);
        }

        // Token regenerado DEPOIS do login: atrelado à nova identidade (o anterior, anônimo, deixa de valer).
        return TypedResults.Ok(new LoginResponse(result.Value, antiforgery.GetAndStoreTokens(http).RequestToken!));
    }

    private static async Task<IResult> TwoFactor(
        HttpContext http,
        TwoFactorRequest? request,
        SessionService sessions,
        AuthAbuseLimiter limiter,
        ClientOrigin origin,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        var from = origin.Of(http);
        if (!limiter.TryAcquireTwoFactor(from, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthRateLimited));
        }

        if (string.IsNullOrWhiteSpace(request?.Code))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["code"] = ["Informe o código."] }));
        }

        var result = await sessions.CompleteTwoFactorAsync(http, request.Code, from, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(new LoginResponse(result.Value, antiforgery.GetAndStoreTokens(http).RequestToken!))
            : new ProblemResult(result.Error!);
    }

    private static async Task<IResult> Reauth(HttpContext http, ReauthRequest? request, SessionService sessions, ClientOrigin origin, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request?.Password))
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["password"] = ["Informe a senha."] }));
        }

        var result = await sessions.ReauthenticateAsync(http, request.Password, origin.Of(http), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> Logout(HttpContext http, SessionService sessions, ClientOrigin origin, IAntiforgery antiforgery, CancellationToken cancellationToken)
    {
        await sessions.LogoutAsync(http, origin.Of(http), cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new CsrfResponse(antiforgery.GetAndStoreTokens(http).RequestToken!));
    }

    private static async Task<IResult> LogoutAll(HttpContext http, SessionService sessions, ClientOrigin origin, IAntiforgery antiforgery, CancellationToken cancellationToken)
    {
        var result = await sessions.LogoutAllAsync(http, origin.Of(http), cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(new CsrfResponse(antiforgery.GetAndStoreTokens(http).RequestToken!))
            : new ProblemResult(result.Error!);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.Ok<SessionResponse> Current(ClaimsPrincipal user)
    {
        var id = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : Guid.Empty;
        var start = SessionClaims.ReadTimestamp(user, SessionClaims.AuthStartUtc) ?? DateTimeOffset.UnixEpoch;
        return TypedResults.Ok(new SessionResponse(id, start, SessionClaims.IsOperator(user), SessionClaims.ReadActiveTenant(user)));
    }

    /// <summary>Corpo do login. Sem <c>tenantId</c> nem papel: o servidor decide.</summary>
    public sealed record LoginRequest(string? Email, string? Password);

    public sealed record TwoFactorRequest(string? Code);

    public sealed record ReauthRequest(string? Password);

    public sealed record CsrfResponse(string RequestToken);

    public sealed record LoginResponse(Guid UserId, string RequestToken);

    public sealed record SessionResponse(Guid UserId, DateTimeOffset AuthStartUtc, bool IsOperator, Guid? ActiveTenantId);

    /// <summary>
    /// Corpo de seleção de tenant: o <c>tenantId</c> é a ÚNICA entrada deste tipo e serve só para ser validado contra as memberships do
    /// usuário (nunca define escopo por si). Sem papel.
    /// </summary>
    public sealed record SelectTenantRequest(Guid? TenantId);

    public sealed record SessionTenantResponse(Guid TenantId, string Slug, string DisplayName, string Role);

    public sealed record SessionTenantsResponse(IReadOnlyList<SessionTenantResponse> Items);
}
