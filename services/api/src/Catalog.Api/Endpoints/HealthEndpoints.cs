using Catalog.Application.Persistence;

namespace Catalog.Api.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Liveness: sem nenhuma dependência.
        app.MapGet("/health/live", () => TypedResults.Ok(new HealthBody("live"))).ExcludeFromDescription();

        // Readiness: banco, migrations e papel de banco (ADR-0003 d). Corpo mínimo: o detalhe vai para o log, nunca para o cliente.
        app.MapGet("/health/ready", async (IReadinessService readiness, CancellationToken cancellationToken) =>
        {
            var report = await readiness.CheckAsync(cancellationToken).ConfigureAwait(false);
            return report.Ready
                ? Results.Json(new HealthBody("ready"))
                : Results.Json(new HealthBody("not_ready"), statusCode: StatusCodes.Status503ServiceUnavailable);
        }).ExcludeFromDescription();

        return app;
    }

    public sealed record HealthBody(string Status);
}
