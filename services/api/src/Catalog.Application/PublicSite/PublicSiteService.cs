using Catalog.Application.Errors;
using Catalog.Domain.Hosting;

namespace Catalog.Application.PublicSite;

public sealed class PublicSiteOptions
{
    public const string SectionName = "PublicSite";

    /// <summary>Falhas de chave por origem (IP) por minuto; a partir da seguinte, 429 (ADR c: 10/min).</summary>
    public int InvalidKeyPerOriginPerMinute { get; set; } = 10;

    /// <summary>Requisições por service_client por minuto que RESOLVEM um host do snapshot (400/404 não contam aqui).</summary>
    public int PerClientPerMinute { get; set; } = 3000;

    /// <summary>Requisições por (service_client + host conhecido) por minuto.</summary>
    public int PerClientHostPerMinute { get; set; } = 600;

    /// <summary>
    /// Requisições por service_client que NÃO resolvem (host inválido ou fora do snapshot; um balde só, memória limitada). Protege a CPU;
    /// não há consulta ao banco por host.
    /// </summary>
    public int UnknownHostPerClientPerMinute { get; set; } = 600;
}

/// <summary>
/// Caso de uso de <c>GET /api/v1/public/site</c>. O tenant vem SÓ do host verificado (entrada <c>X-Catalog-Host</c> já
/// separada pela camada HTTP); desconhecido, pendente, removido, suspenso e offboarding seguem o MESMO caminho:
/// ausência no snapshot, mesmo balde de limite, mesmo erro.
/// </summary>
public sealed class PublicSiteService(
    TenantSnapshotStore store,
    FixedWindowRateLimiter invalidKeyLimiter,
    FixedWindowRateLimiter requestLimiter,
    PublicSiteOptions options)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public (Result<PublicSite> Result, TimeSpan? RetryAfter) Resolve(string? serviceKey, string? hostHeader, string origin)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        var snapshot = store.Current;
        if (snapshot is null)
        {
            return (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.ServiceUnavailable)), null);
        }

        var client = ServiceKeys.Match(serviceKey, snapshot.Clients);
        if (client is null)
        {
            // Só falhas contam: quem apresenta chave válida nunca é bloqueado por IP compartilhado (egresso da Vercel).
            return invalidKeyLimiter.TryAcquire(origin, options.InvalidKeyPerOriginPerMinute, Minute, out var wait)
                ? (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.ServiceKeyInvalid)), null)
                : (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.RateLimited)), wait);
        }

        // Pedido que NÃO resolve (host inválido, desconhecido, pendente, removido, suspenso, offboarding) só consome o balde
        // dos desconhecidos: uma rajada de hosts aleatórios nunca esgota o limite do cliente nem o balde de um host legítimo.
        var normalized = HostNormalizer.Normalize(hostHeader);
        var entry = normalized.IsValid ? snapshot.Find(normalized.Host) : null;
        if (entry is null)
        {
            if (!requestLimiter.TryAcquire($"u:{client.Id:N}", options.UnknownHostPerClientPerMinute, Minute, out var unknownWait))
            {
                return (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.RateLimited)), unknownWait);
            }

            return (Result<PublicSite>.Fail(ErrorCatalog.Get(normalized.IsValid ? ErrorCodes.SiteNotFound : ErrorCodes.HostInvalid)), null);
        }

        // Só hosts que existem no snapshot contam. ORDEM IMPORTA (R1): primeiro o balde do próprio host e só se ele passar o
        // global do cliente. Assim quem martela UM host público gasta no máximo PerClientHostPerMinute do global e nunca
        // consegue esgotar a resolução dos outros tenants do mesmo cliente de serviço.
        if (!requestLimiter.TryAcquire($"h:{client.Id:N}:{normalized.Host}", options.PerClientHostPerMinute, Minute, out var hostWait))
        {
            return (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.RateLimited)), hostWait);
        }

        if (!requestLimiter.TryAcquire("c:" + client.Id.ToString("N"), options.PerClientPerMinute, Minute, out var clientWait))
        {
            return (Result<PublicSite>.Fail(ErrorCatalog.Get(ErrorCodes.RateLimited)), clientWait);
        }

        return (Result<PublicSite>.Ok(new PublicSite(entry.TenantSlug, entry.PublicationVersion)), null);
    }
}
