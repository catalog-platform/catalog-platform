using Catalog.Api.Http;
using Microsoft.AspNetCore.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.Api.Observability;

/// <summary>
/// Acrescenta <c>traceId</c>, <c>requestId</c>, <c>tenantId</c>, <c>userId</c> e <c>operation</c>.
/// <c>tenantId</c>/<c>userId</c> vêm de <c>HttpContext.Items</c> (preenchidos por S2+; ids não pessoais). Sem requisição, ficam nulos.
/// </summary>
public sealed class RequestContextEnricher(IHttpContextAccessor accessor) : ILogEventEnricher
{
    public const string TenantIdItem = "tenantId";
    public const string UserIdItem = "userId";

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);
        var context = accessor.HttpContext;

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("traceId", context is null ? System.Diagnostics.Activity.Current?.Id : ProblemResult.TraceIdOf(context)));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("requestId", context?.TraceIdentifier));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("tenantId", context?.Items[TenantIdItem]?.ToString()));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("userId", context?.Items[UserIdItem]?.ToString()));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("operation", context is null ? null : OperationOf(context)));
    }

    /// <summary>Rota templada (nunca o caminho real nem a query), ex.: <c>GET /api/v1/ping</c>.</summary>
    public static string OperationOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pattern = RouteOf(context);
        return pattern is null ? "(sem rota)" : $"{context.Request.Method} {pattern}";
    }

    /// <summary>Template da rota; após exceção o handler limpa o endpoint, então usa o guardado em <c>IExceptionHandlerFeature</c>.</summary>
    public static string? RouteOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var endpoint = context.GetEndpoint() ?? context.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
        return (endpoint as RouteEndpoint)?.RoutePattern.RawText;
    }
}
