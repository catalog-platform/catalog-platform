using System.Globalization;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Redefinição de senha (anônima) e 2º fator TOTP (sessão). Mutações exigem origem permitida e <c>X-XSRF-TOKEN</c> (CsrfMiddleware) e as
/// respostas saem com <c>Cache-Control: private, no-store</c> (AuthNoStoreMiddleware). Segredos (TOTP, códigos de recuperação) só aparecem
/// nas respostas de cadastro/regeneração, UMA vez; nunca em log, evento nem exemplo de OpenAPI.
/// </summary>
public static class PasswordAndMfaEndpoints
{
    public const string PasswordPrefix = "/api/v1/password";
    public const string MfaPrefix = "/api/v1/mfa";

    public static IEndpointRouteBuilder MapPasswordAndMfaEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var reset = app.NewVersionedApi("Senha")
            .MapGroup(PasswordPrefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Senha");

        reset.MapPost("/reset", RequestReset)
            .WithName("RequestPasswordReset")
            .WithSummary("Pede a redefinição de senha por e-mail.")
            .WithDescription("A resposta é IGUAL (status, corpo, caminho e consultas) para e-mail existente e inexistente, e não espera o envio do e-mail "
                + "(assíncrono). O link usa a URL base da configuração. Limite por IP (429) e por identificador (silencioso).")
            .Produces<ResetAcceptedResponse>(StatusCodes.Status202Accepted)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType);

        reset.MapPost("/reset/confirm", ConfirmReset)
            .WithName("ConfirmPasswordReset")
            .WithSummary("Conclui a redefinição com o token do e-mail e a nova senha.")
            .WithDescription("Token expirado (30 min), usado ou adulterado: erro único 422 PASSWORD_RESET_INVALID. A troca rotaciona o SecurityStamp "
                + "(derruba as sessões) e não confirma o e-mail por si só.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable, ProblemResult.ContentType);

        var mfa = app.NewVersionedApi("Segundo fator")
            .MapGroup(MfaPrefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Segundo fator")
            .RequireAuthorization();

        mfa.MapGet("/", Status)
            .WithName("GetMfaStatus")
            .WithSummary("Estado do 2º fator da conta (ativo, cadastro pendente, códigos de recuperação restantes).")
            .Produces<MfaStatusResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType);

        mfa.MapPost("/setup", Setup)
            .RequireRecentReauth()
            .WithName("BeginMfaEnrollment")
            .WithSummary("Inicia o cadastro do 2º fator: devolve o segredo e a URI otpauth (QR no cliente). Exige reautenticação recente.")
            .WithDescription("O segredo aparece só nesta resposta. O 2º fator só vale depois de confirmado com o primeiro código.")
            .Produces<MfaEnrollmentResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType);

        mfa.MapPost("/confirm", Confirm)
            .WithName("ConfirmMfaEnrollment")
            .WithSummary("Confirma o cadastro com o primeiro código, ativa o 2º fator e devolve os códigos de recuperação (uma vez).")
            .Produces<RecoveryCodesResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType);

        mfa.MapPost("/disable", Disable)
            .WithName("DisableMfa")
            .WithSummary("Desativa o 2º fator: exige a senha E um segundo fator (código TOTP ou de recuperação). Operador não desativa.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable, ProblemResult.ContentType);

        mfa.MapPost("/recovery-codes", Regenerate)
            .WithName("RegenerateRecoveryCodes")
            .WithSummary("Gera um conjunto novo de códigos de recuperação (os antigos deixam de valer): exige senha e segundo fator.")
            .Produces<RecoveryCodesResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable, ProblemResult.ContentType);

        return app;
    }

    private static string Retry(TimeSpan retryAfter) => Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

    private static ProblemResult Invalid(string field, string message) =>
        new(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { [field] = [message] }));

    private static async Task<IResult> RequestReset(
        HttpContext http, ResetRequest? request, PasswordResetService reset, AuthAbuseLimiter limiter, ClientOrigin origin, CancellationToken cancellationToken)
    {
        var from = origin.Of(http);
        if (!limiter.TryAcquireResetRequest(from, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Retry(retryAfter);
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthRateLimited));
        }

        if (string.IsNullOrWhiteSpace(request?.Email) || request.Email.Length > Catalog.Domain.Authentication.EmailNormalizer.MaxLength)
        {
            return Invalid("email", "Informe o e-mail.");
        }

        await reset.RequestAsync(request.Email, from, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return TypedResults.Accepted((string?)null, new ResetAcceptedResponse(true));
    }

    private static async Task<IResult> ConfirmReset(
        HttpContext http, ResetConfirmRequest? request, PasswordResetService reset, AuthAbuseLimiter limiter, ClientOrigin origin, CancellationToken cancellationToken)
    {
        var from = origin.Of(http);
        if (!limiter.TryAcquireResetConfirm(from, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Retry(retryAfter);
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthRateLimited));
        }

        var fields = new Dictionary<string, string[]>();
        if (request?.UserId is null)
        {
            fields["userId"] = ["Informe o link completo."];
        }

        if (string.IsNullOrEmpty(request?.Token))
        {
            fields["token"] = ["Informe o link completo."];
        }

        if (string.IsNullOrEmpty(request?.NewPassword))
        {
            fields["newPassword"] = ["Informe a nova senha."];
        }

        if (fields.Count > 0)
        {
            return new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields));
        }

        var result = await reset.ConfirmAsync(request!.UserId, request.Token, request.NewPassword, from, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<AppUser?> CurrentUserAsync(HttpContext http, UserManager<AppUser> users) =>
        await users.GetUserAsync(http.User).ConfigureAwait(false);

    private static ProblemResult Expired() => new(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));

    private static async Task<IResult> Status(HttpContext http, UserManager<AppUser> users, MfaService mfa, CancellationToken cancellationToken)
    {
        if (await CurrentUserAsync(http, users).ConfigureAwait(false) is not { } user)
        {
            return Expired();
        }

        var status = await mfa.StatusAsync(user, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new MfaStatusResponse(status.Enabled, status.Pending, status.RecoveryCodesRemaining));
    }

    private static async Task<IResult> Setup(HttpContext http, UserManager<AppUser> users, MfaService mfa, ClientOrigin origin, CancellationToken cancellationToken)
    {
        if (await CurrentUserAsync(http, users).ConfigureAwait(false) is not { } user)
        {
            return Expired();
        }

        var result = await mfa.BeginEnrollmentAsync(user, origin.Of(http), http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(start => TypedResults.Ok(new MfaEnrollmentResponse(start.Secret, start.OtpAuthUri)));
    }

    private static async Task<IResult> Confirm(
        HttpContext http, MfaCodeRequest? request, UserManager<AppUser> users, MfaService mfa, SessionService sessions, ClientOrigin origin, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request?.Code))
        {
            return Invalid("code", "Informe o código.");
        }

        if (await CurrentUserAsync(http, users).ConfigureAwait(false) is not { } user)
        {
            return Expired();
        }

        var result = await mfa.ConfirmEnrollmentAsync(user, request.Code, origin.Of(http), http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new ProblemResult(result.Error!);
        }

        // O stamp foi rotacionado (derruba as OUTRAS sessões); esta segue com ticket novo e mfa_at_utc = agora.
        await sessions.RefreshAfterSecurityChangeAsync(http, mfaVerifiedNow: true).ConfigureAwait(false);
        return TypedResults.Ok(new RecoveryCodesResponse([.. result.Value]));
    }

    private static async Task<IResult> Disable(
        HttpContext http, MfaProofRequest? request, UserManager<AppUser> users, MfaService mfa, SessionService sessions, ClientOrigin origin, CancellationToken cancellationToken)
    {
        if (ProofFields(request) is { } invalid)
        {
            return invalid;
        }

        if (await CurrentUserAsync(http, users).ConfigureAwait(false) is not { } user)
        {
            return Expired();
        }

        var result = await mfa.DisableAsync(user, request!.Password, request.Code, origin.Of(http), http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new ProblemResult(result.Error!);
        }

        await sessions.RefreshAfterSecurityChangeAsync(http, mfaVerifiedNow: false).ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> Regenerate(
        HttpContext http, MfaProofRequest? request, UserManager<AppUser> users, MfaService mfa, SessionService sessions, ClientOrigin origin, CancellationToken cancellationToken)
    {
        if (ProofFields(request) is { } invalid)
        {
            return invalid;
        }

        if (await CurrentUserAsync(http, users).ConfigureAwait(false) is not { } user)
        {
            return Expired();
        }

        var result = await mfa.RegenerateRecoveryCodesAsync(user, request!.Password, request.Code, origin.Of(http), http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return new ProblemResult(result.Error!);
        }

        await sessions.RefreshAfterSecurityChangeAsync(http, mfaVerifiedNow: true).ConfigureAwait(false);
        return TypedResults.Ok(new RecoveryCodesResponse([.. result.Value]));
    }

    private static ProblemResult? ProofFields(MfaProofRequest? request)
    {
        var fields = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(request?.Password))
        {
            fields["password"] = ["Informe a senha."];
        }

        if (string.IsNullOrWhiteSpace(request?.Code))
        {
            fields["code"] = ["Informe o código."];
        }

        return fields.Count == 0 ? null : new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields));
    }

    public sealed record ResetRequest(string? Email);

    public sealed record ResetAcceptedResponse(bool Accepted);

    public sealed record ResetConfirmRequest(Guid? UserId, string? Token, string? NewPassword);

    public sealed record MfaCodeRequest(string? Code);

    public sealed record MfaProofRequest(string? Password, string? Code);

    public sealed record MfaStatusResponse(bool Enabled, bool Pending, int RecoveryCodesRemaining);

    public sealed record MfaEnrollmentResponse(string Secret, string OtpAuthUri);

    public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);
}
