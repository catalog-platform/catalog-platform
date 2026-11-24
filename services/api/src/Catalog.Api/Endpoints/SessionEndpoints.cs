using System.Globalization;
using System.Security.Claims;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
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

        return app;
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
        return TypedResults.Ok(new SessionResponse(id, start, SessionClaims.IsOperator(user)));
    }

    /// <summary>Corpo do login. Sem <c>tenantId</c> nem papel: o servidor decide.</summary>
    public sealed record LoginRequest(string? Email, string? Password);

    public sealed record CsrfResponse(string RequestToken);

    public sealed record LoginResponse(Guid UserId, string RequestToken);

    public sealed record SessionResponse(Guid UserId, DateTimeOffset AuthStartUtc, bool IsOperator);
}
