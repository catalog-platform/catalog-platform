namespace Catalog.Api.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Liveness: sem nenhuma dependência.
        app.MapGet("/health/live", () => TypedResults.Ok(new HealthBody("live"))).ExcludeFromDescription();

        // Readiness: por ora igual ao live. A S1 acrescenta banco, migrations e a checagem do papel de banco
        // (ADR-0003 d). Não fingir prontidão de dependência que ainda não existe.
        app.MapGet("/health/ready", () => TypedResults.Ok(new HealthBody("ready"))).ExcludeFromDescription();

        return app;
    }

    public sealed record HealthBody(string Status);
}
