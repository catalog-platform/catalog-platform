using System.Net;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

public sealed class ClientOriginOptions
{
    public const string SectionName = "Network";

    /// <summary>
    /// Cabeçalho de IP do proxy CONFIÁVEL (Fly: <c>Fly-Client-IP</c>). Vazio = só o IP da conexão. Só configure um
    /// cabeçalho que o proxy sobrescreve; um cabeçalho que o cliente consegue forjar anularia o limite por origem.
    /// </summary>
    public string? ClientIpHeader { get; set; }
}

/// <summary>Origem da requisição para limites de falha. Só serve a rate limit; nunca a decisão de tenant.</summary>
public sealed class ClientOrigin(IOptions<ClientOriginOptions> options)
{
    public string Of(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var header = options.Value.ClientIpHeader;
        if (!string.IsNullOrWhiteSpace(header)
            && context.Request.Headers.TryGetValue(header, out var values)
            && values.Count == 1
            && IPAddress.TryParse(values[0], out var forwarded))
        {
            return forwarded.ToString();
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
