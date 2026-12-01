using Asp.Versioning;
using Catalog.Api.Http;

namespace Catalog.Api.Endpoints;

public static class V1Endpoints
{
    public const string Prefix = "/api/v1";

    public static IEndpointRouteBuilder MapV1Endpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var v1 = app.NewVersionedApi("Sistema")
            .MapGroup(Prefix)
            .HasApiVersion(new ApiVersion(1, 0));

        v1.MapGet("/ping", (TimeProvider time) => TypedResults.Ok(new PingResponse("v1", time.GetUtcNow())))
            .WithName("Ping")
            .WithSummary("Verifica que a API v1 responde.")
            .WithDescription("Endpoint trivial de versão. Não acessa banco nem exige autenticação.")
            .WithTags("Sistema")
            .Produces<PingResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status500InternalServerError, ProblemResult.ContentType);

        return app;
    }

    /// <summary>Resposta do ping: versão da API e hora UTC do servidor (via <see cref="TimeProvider"/>).</summary>
    public sealed record PingResponse(string Version, DateTimeOffset TimeUtc);
}
