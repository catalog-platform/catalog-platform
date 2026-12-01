using Catalog.Application.Errors;
using Microsoft.AspNetCore.Antiforgery;

namespace Catalog.Api.Http;

/// <summary>
/// Camadas 2 e 3 do CSRF para toda mutação sob <c>/api/v1</c> (exceto <c>/api/v1/public</c>, servidor-a-servidor sem cookie), INCLUSIVE o login:
/// (2) <see cref="OriginPolicy"/> -> 403 <c>ORIGIN_NOT_ALLOWED</c>; (3) token antiforgery em <c>X-XSRF-TOKEN</c> -> 403 <c>CSRF_INVALID</c>.
/// A camada 1 é <c>SameSite=Strict</c> nos cookies. Mutação por GET é proibida por convenção (teste de rotas).
/// </summary>
public sealed class CsrfMiddleware(RequestDelegate next, AllowedOrigins allowlist, IAntiforgery antiforgery)
{
    public const string HeaderName = "X-XSRF-TOKEN";

    private static readonly PathString ApiPrefix = new("/api/v1");
    private static readonly PathString PublicPrefix = new("/api/v1/public");

    public static bool IsProtected(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Path.StartsWithSegments(ApiPrefix, StringComparison.OrdinalIgnoreCase)
            && !request.Path.StartsWithSegments(PublicPrefix, StringComparison.OrdinalIgnoreCase)
            && !HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method)
            && !HttpMethods.IsOptions(request.Method)
            && !HttpMethods.IsTrace(request.Method);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsProtected(context.Request))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var request = context.Request;
        var origins = request.Headers.Origin;
        var origin = origins.Count == 0 ? null : (origins.Count == 1 ? origins[0] : ",");
        var self = $"{request.Scheme}://{request.Host}";
        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();
        if (!OriginPolicy.IsAllowed(origin, string.IsNullOrEmpty(fetchSite) ? null : fetchSite, allowlist, self))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.OriginNotAllowed)).ConfigureAwait(false);
            return;
        }

        if (!request.Headers.TryGetValue(HeaderName, out var token) || token.Count != 1 || string.IsNullOrWhiteSpace(token[0])
            || !await antiforgery.IsRequestValidAsync(context).ConfigureAwait(false))
        {
            await ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.CsrfInvalid)).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }
}

/// <summary>
/// <c>Cache-Control: private, no-store</c> em respostas autenticadas e nas rotas de sessão/tenant (também 401/403/429 dessas rotas).
/// Gravado em <c>OnStarting</c>, quando <c>HttpContext.User</c> já está resolvido. <c>/api/v1/public</c> mantém o <c>no-store</c> próprio.
/// </summary>
public sealed class AuthNoStoreMiddleware(RequestDelegate next)
{
    public const string Value = "private, no-store";

    private static readonly PathString ApiPrefix = new("/api/v1");
    private static readonly PathString PublicPrefix = new("/api/v1/public");
    private static readonly PathString[] AlwaysPrivate = [new("/api/v1/session"), new("/api/v1/tenant"), new("/api/v1/password"), new("/api/v1/mfa")];

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var path = context.Request.Path;
        if (path.StartsWithSegments(ApiPrefix, StringComparison.OrdinalIgnoreCase) && !path.StartsWithSegments(PublicPrefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.OnStarting(static state =>
            {
                var http = (HttpContext)state;
                var always = Array.Exists(AlwaysPrivate, p => http.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
                if (always || http.User.Identity?.IsAuthenticated == true)
                {
                    http.Response.Headers.CacheControl = Value;
                    http.Response.Headers.Pragma = "no-cache";
                }

                return Task.CompletedTask;
            }, context);
        }

        return next(context);
    }
}
