using System.Globalization;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.PublicSite;
using Microsoft.AspNetCore.Mvc;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Endpoints públicos servidor-a-servidor (BFF do storefront). Autorizados SOMENTE por <c>X-Service-Key</c>; sessão,
/// cookie e <c>Authorization</c> são ignorados. O tenant vem SÓ de <c>X-Catalog-Host</c>: <c>Host</c>,
/// <c>X-Forwarded-Host</c> e <c>Forwarded</c> nunca são lidos (T2) e não existe parâmetro <c>tenantId</c>.
/// </summary>
public static class PublicSiteEndpoints
{
    public const string PublicPrefix = "/api/v1/public";
    public const string ServiceKeyHeader = "X-Service-Key";
    public const string CatalogHostHeader = "X-Catalog-Host";

    public static IEndpointRouteBuilder MapPublicSiteEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.NewVersionedApi("Público")
            .MapGroup(PublicPrefix)
            .HasApiVersion(new ApiVersion(1, 0));

        // Respostas variam por X-Catalog-Host/X-Service-Key: nenhuma cache intermediária pode guardá-las.
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context).ConfigureAwait(false);
        });

        group.MapGet("/site", Site)
            .WithName("GetPublicSite")
            .WithSummary("Resolve o site pelo host verificado.")
            .WithDescription("Servidor-a-servidor. Autoriza por X-Service-Key; o tenant é o do host verificado em X-Catalog-Host. "
                + "Host desconhecido, pendente, removido ou de tenant suspenso/em offboarding recebe a MESMA resposta 404 SITE_NOT_FOUND.")
            .WithTags("Público")
            .Produces<PublicSiteResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable, ProblemResult.ContentType);

        return app;
    }

    private static IResult Site(
        HttpContext context,
        PublicSiteService service,
        ClientOrigin origin,
        [FromHeader(Name = ServiceKeyHeader)] string? serviceKey,
        [FromHeader(Name = CatalogHostHeader)] string? catalogHost)
    {
        var (result, retryAfter) = service.Resolve(serviceKey, catalogHost, origin.Of(context));
        if (retryAfter is { } wait)
        {
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return result.ToHttpResult(site => TypedResults.Ok(new PublicSiteResponse(site.TenantSlug, site.PublicationVersion)));
    }

    /// <summary>Corpo mínimo e estável. <c>tenantSlug</c> é o identificador PÚBLICO; o id interno do tenant nunca sai.</summary>
    public sealed record PublicSiteResponse(string TenantSlug, long PublicationVersion);
}
