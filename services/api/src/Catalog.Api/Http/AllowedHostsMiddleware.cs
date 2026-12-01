using Catalog.Api.Configuration;
using Catalog.Application.Errors;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>Host fora de <c>AllowedHosts</c> -> 400 HOST_INVALID (ProblemDetails).</summary>
public sealed class AllowedHostsMiddleware(RequestDelegate next, IOptions<AllowedHostsOptions> options)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return options.Value.IsAllowed(context.Request.Headers.Host.ToString())
            ? next(context)
            : ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.HostInvalid));
    }
}
