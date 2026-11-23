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

        endpoints.MapPost("/__test/read", async (HttpContext context) =>
        {
            await context.Request.Body.CopyToAsync(Stream.Null);
            return Results.Ok();
        }).ExcludeFromDescription();

        // Rota de TENANT de teste (as reais chegam na S4): exige sessão. A chave de serviço NÃO pode autorizá-la.
        endpoints.MapGet("/api/v1/tenant/__probe", (HttpContext context) =>
            context.Request.Headers["X-Test-Session"] == "valid"
                ? Results.Ok()
                : new ProblemResult(Catalog.Application.Errors.ErrorCatalog.Get(Catalog.Application.Errors.ErrorCodes.AuthSessionExpired))).ExcludeFromDescription();

        endpoints.MapGet("/__test/items/{id}", (string id) => Results.Ok(id)).ExcludeFromDescription();

        endpoints.MapPost("/__test/echo", (HttpContext context, ILogger<TestEndpoints> logger) =>
        {
            var h = context.Request.Headers;
            // Registra cada cabeçalho sensível POR NOME, com o valor cru: só a redação evita o vazamento.
            logger.LogInformation(
                "Cabecalhos {Authorization} {Cookie} {XServiceKey} {SetCookie} {Email}",
                h.Authorization.ToString(),
                h.Cookie.ToString(),
                h["X-Service-Key"].ToString(),
                "sid=SENTINEL_SETCOOKIE",
                "SENTINEL_LOG_EMAIL");
            logger.LogInformation("Contato {@Dados} {@Headers}", new { Email = "SENTINEL_OBJ", Phone = "SENTINEL_FONE" }, h);
            context.Response.Headers.SetCookie = "sid=SENTINEL_SETCOOKIE; HttpOnly";
            return Results.Ok();
        }).ExcludeFromDescription();
    }
}
