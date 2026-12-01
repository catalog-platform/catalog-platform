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

    /// <summary>
    /// O TLS termina no proxy (Fly): a API recebe http, mas o antiforgery com cookie <c>Secure</c> exige requisição https. Com
    /// <c>true</c> a API trata toda requisição como https (só atrás de proxy que força TLS; os cookies <c>__Host-</c> são sempre Secure).
    /// </summary>
    public bool AssumeHttps { get; set; }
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
            return Canonical(forwarded);
        }

        return context.Connection.RemoteIpAddress is { } remote ? Canonical(remote) : "unknown";
    }

    /// <summary>IPv4 como está; IPv6 agrupado no /64 (um cliente controla um /64 inteiro: sem isso cada endereço seria uma "origem nova").</summary>
    public static string Canonical(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes).ToString() + "/64";
    }
}
