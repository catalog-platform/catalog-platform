using Catalog.Api.Configuration;
using Catalog.Application.Errors;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>
/// Corpo acima do limite -> 413 PAYLOAD_TOO_LARGE. Confere Content-Length antes de ler e fixa o limite
/// para corpo sem tamanho (chunked), onde o Kestrel lança BadHttpRequestException 413 (tratada no handler global).
/// </summary>
public sealed class RequestLimitsMiddleware(RequestDelegate next, IOptions<ApiLimitsOptions> options)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var max = options.Value.MaxRequestBodyBytes;

        if (context.Request.ContentLength is { } length && length > max)
        {
            return ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.PayloadTooLarge));
        }

        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = max;
        }

        return next(context);
    }
}
