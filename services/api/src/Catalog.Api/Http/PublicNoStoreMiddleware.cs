namespace Catalog.Api.Http;

/// <summary>
/// Todo o prefixo <c>/api/v1/public</c> responde <c>Cache-Control: no-store</c>: 200 e também 400/401/404/405/429/503, rota
/// inexistente e erro não tratado. O cabeçalho é gravado em <c>OnStarting</c> (no começo do pipeline), então vale mesmo quando
/// um handler de exceção limpa a resposta. As respostas variam por X-Catalog-Host e X-Service-Key; nenhum cache pode guardá-las.
/// </summary>
public sealed class PublicNoStoreMiddleware(RequestDelegate next)
{
    private static readonly PathString Prefix = new("/api/v1/public");

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Request.Path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.OnStarting(static state =>
            {
                ((HttpContext)state).Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }, context);
        }

        return next(context);
    }
}
