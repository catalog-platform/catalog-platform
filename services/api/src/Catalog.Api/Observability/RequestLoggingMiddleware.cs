namespace Catalog.Api.Observability;

/// <summary>
/// Log de requisição só com método, rota templada, status e duração. Não lê nem registra corpo, query string,
/// cabeçalhos nem o caminho real (que pode conter identificadores).
/// </summary>
public sealed partial class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger, TimeProvider time)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var start = time.GetTimestamp();
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            var elapsed = Math.Round(time.GetElapsedTime(start).TotalMilliseconds, 2);
            var route = RequestContextEnricher.RouteOf(context) ?? "(sem rota)";
            var isHealth = route.StartsWith("/health", StringComparison.Ordinal);
            LogRequest(
                logger,
                isHealth ? LogLevel.Debug : LogLevel.Information,
                context.Request.Method,
                route,
                context.Response.StatusCode,
                elapsed);
        }
    }

    [LoggerMessage(Message = "HTTP {Method:l} {Route:l} respondeu {StatusCode} em {durationMs} ms")]
    private static partial void LogRequest(ILogger logger, LogLevel level, string method, string route, int statusCode, double durationMs);
}
