using System.Diagnostics.CodeAnalysis;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.Api.Observability;

/// <summary>
/// Impede que objetos de requisição/resposta (cabeçalhos, query, formulário, cookies, corpo) sejam
/// destruturados em log com <c>{@obj}</c>: viram apenas a máscara.
/// </summary>
public sealed class SensitiveTypesDestructuringPolicy : IDestructuringPolicy
{
    private static readonly Type[] Blocked =
    [
        typeof(HttpContext), typeof(HttpRequest), typeof(HttpResponse),
        typeof(IHeaderDictionary), typeof(IQueryCollection), typeof(IFormCollection),
        typeof(IRequestCookieCollection), typeof(Stream),
    ];

    public bool TryDestructure(object value, ILogEventPropertyValueFactory propertyValueFactory, [NotNullWhen(true)] out LogEventPropertyValue? result)
    {
        ArgumentNullException.ThrowIfNull(value);
        var type = value.GetType();
        if (Blocked.Any(b => b.IsAssignableFrom(type)))
        {
            result = new ScalarValue(Redactor.Mask);
            return true;
        }

        result = null;
        return false;
    }
}
