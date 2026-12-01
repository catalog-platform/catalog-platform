namespace Catalog.Application.PublicSite;

/// <summary>Linha de domínio <c>verified</c> de tenant <c>active</c>, como lida do banco.</summary>
public sealed record TenantDomainRow(string Hostname, Guid TenantId, string TenantSlug, long PublicationVersion);

/// <summary>Cliente de serviço ativo: só hashes SHA-256 (32 bytes); a chave em texto nunca existe no servidor.</summary>
public sealed record ServiceClientRow(Guid Id, byte[] KeyHash1, byte[]? KeyHash2);

public sealed record DirectoryData(IReadOnlyList<TenantDomainRow> Domains, IReadOnlyList<ServiceClientRow> Clients);

/// <summary>Fonte do snapshot (implementada na Infrastructure, papel catalog_app, sem contexto de tenant).</summary>
public interface ITenantDirectorySource
{
    Task<DirectoryData> LoadAsync(CancellationToken cancellationToken);
}

/// <summary>Entrada do snapshot: o que a resolução devolve. <c>TenantId</c> é interno e nunca sai na resposta pública.</summary>
public sealed record SiteEntry(Guid TenantId, string TenantSlug, long PublicationVersion, string CacheKey);

/// <summary>Chave de cache (T6): sempre tenantId + hostname + versão de publicação; nunca slug sozinho.</summary>
public static class SiteCacheKey
{
    public static string For(Guid tenantId, string host, long publicationVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        return $"{tenantId:N}|{host}|{publicationVersion}";
    }
}

/// <summary>Resposta pública mínima e estável de <c>GET /api/v1/public/site</c>. Sem identificador interno.</summary>
public sealed record PublicSite(string TenantSlug, long PublicationVersion);
