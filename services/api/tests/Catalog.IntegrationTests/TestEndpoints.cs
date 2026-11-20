using Catalog.Api.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Catalog.IntegrationTests;

internal sealed class TestEndpoints : IEndpointContributor
{
    public void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/__test/boom", () =>
        {
            throw new InvalidOperationException(
                "SENTINEL_SECRET_DETAIL contato SENTINEL_EXC@sentinel.test em C:\\segredo\\caminho.cs SELECT * FROM tabela");
        }).ExcludeFromDescription();

        endpoints.MapGet("/__test/slow", async (HttpContext context) =>
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }).ExcludeFromDescription();

        endpoints.MapPost("/__test/echo", (HttpContext context, ILogger<TestEndpoints> logger) =>
        {
            logger.LogInformation("plain {A}", "x");
            logger.LogInformation("Contato2 {Email}", "x");
            logger.LogInformation("Contato3 {@Dados}", new { Email = "SENTINEL_OBJ" });
            logger.LogInformation("Contato {Email} {@Dados} {@Headers}", "SENTINEL_LOG_EMAIL", new { Email = "SENTINEL_OBJ", Phone = "SENTINEL_FONE" }, context.Request.Headers);
            context.Response.Headers.SetCookie = "sid=SENTINEL_SETCOOKIE; HttpOnly";
            return Results.Ok();
        }).ExcludeFromDescription();
    }
}
