using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>
/// Allowlist EXATA de origens (<c>Cors:AllowedOrigins</c>), compartilhada por CORS e pela camada 2 do CSRF (ADR g, T18).
/// Sem <c>*</c>, sem curinga, sem refletir <c>Origin</c>: cada item é <c>scheme://host[:port]</c> em minúsculas.
/// </summary>
public sealed class AllowedOriginsOptions
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>Mensagem do primeiro item inválido; nulo se a lista é válida (inclusive vazia = nenhuma origem cruzada permitida).</summary>
    public string? Check(bool requireHttps)
    {
        foreach (var origin in AllowedOrigins)
        {
            if (string.IsNullOrWhiteSpace(origin) || origin.Contains('*', StringComparison.Ordinal))
            {
                return "Cors:AllowedOrigins não aceita '*' nem item vazio.";
            }

            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("https" or "http")
                || !string.Equals(origin, Canonical(uri), StringComparison.Ordinal)
                || uri.UserInfo.Length > 0)
            {
                return "Cors:AllowedOrigins: cada item deve ser uma origem exata (scheme://host[:porta], minúsculas, sem caminho nem barra final).";
            }

            if (requireHttps && uri.Scheme != "https")
            {
                return "Cors:AllowedOrigins: em produção só origens https.";
            }
        }

        return null;
    }

    private static string Canonical(Uri uri) => uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
}

public sealed class AllowedOrigins(IOptions<AllowedOriginsOptions> options)
{
    private readonly HashSet<string> _origins = new(options.Value.AllowedOrigins, StringComparer.Ordinal);

    public bool Contains(string origin) => _origins.Contains(origin);

    public IReadOnlyCollection<string> All => _origins;
}

/// <summary>
/// Camada 2 do CSRF (função pura). Mutação só passa com <c>Sec-Fetch-Site: same-origin</c> ou <c>Origin</c> IGUAL a uma origem da
/// allowlist; <c>Origin: null</c>, ausência de <c>Origin</c> e <c>Sec-Fetch-Site</c>, e <c>Origin</c> e <c>Sec-Fetch-Site</c> divergentes
/// (allowlist com <c>cross-site</c>) são negados. Um subdomínio hostil é <c>same-site</c>: só a igualdade exata do <c>Origin</c> o barra.
/// </summary>
public static class OriginPolicy
{
    public static bool IsAllowed(string? origin, string? fetchSite, AllowedOrigins allowlist, string selfOrigin)
    {
        ArgumentNullException.ThrowIfNull(allowlist);
        var site = fetchSite?.Trim().ToLowerInvariant();

        if (origin is null)
        {
            return site == "same-origin";
        }

        if (origin.Length == 0 || string.Equals(origin, "null", StringComparison.Ordinal) || origin.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        var listed = allowlist.Contains(origin);
        var isSelf = string.Equals(origin, selfOrigin, StringComparison.Ordinal);
        return site switch
        {
            null => listed,
            "same-origin" => listed || isSelf,
            "same-site" => listed,
            _ => false, // cross-site, none ou valor desconhecido
        };
    }
}
