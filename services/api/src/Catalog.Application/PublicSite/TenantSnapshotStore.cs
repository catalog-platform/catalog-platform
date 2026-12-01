using Catalog.Domain.Hosting;

namespace Catalog.Application.PublicSite;

public sealed class SiteSnapshot
{
    internal SiteSnapshot(Dictionary<string, SiteEntry> hosts, ServiceClientRow[] clients, DateTimeOffset loadedAt)
    {
        Hosts = hosts;
        Clients = clients;
        LoadedAt = loadedAt;
    }

    // Imutável depois de publicado (copy-on-write): leitura concorrente sem lock.
    internal Dictionary<string, SiteEntry> Hosts { get; }

    public IReadOnlyList<ServiceClientRow> Clients { get; }

    public DateTimeOffset LoadedAt { get; }

    public int HostCount => Hosts.Count;

    /// <summary>Resolve em memória. Host desconhecido, pendente, removido ou de tenant não ativo: simplesmente não está aqui.</summary>
    public SiteEntry? Find(string normalizedHost) => Hosts.GetValueOrDefault(normalizedHost);
}

/// <summary>
/// Snapshot em memória de TODOS os domínios verificados de tenants ativos + clientes de serviço (ADR-0003 c, N6c).
/// Falha fechada: sem carga, ou mais velho que <c>MaxStaleness</c>, ou limpo na reconexão do listener = indisponível.
/// Não há cache negativo: ausência no snapshot é a resposta, sem consulta ao banco.
/// </summary>
public sealed class TenantSnapshotStore(TimeProvider time, TimeSpan maxStaleness)
{
    private readonly Lock _gate = new();
    private SiteSnapshot? _current;
    private long _generation;

    /// <summary>Incrementa a cada NOTIFY/pedido de purga; o recarregador repete a carga se mudou durante ela.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Snapshot vigente, ou null se nunca carregou, foi limpo ou venceu.</summary>
    public SiteSnapshot? Current
    {
        get
        {
            var snapshot = Volatile.Read(ref _current);
            return snapshot is not null && time.GetUtcNow() - snapshot.LoadedAt <= maxStaleness ? snapshot : null;
        }
    }

    public long BumpGeneration() => Interlocked.Increment(ref _generation);

    public int Replace(DirectoryData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var hosts = new Dictionary<string, SiteEntry>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var row in data.Domains)
        {
            var normalized = HostNormalizer.Normalize(row.Hostname);
            if (!normalized.IsValid)
            {
                skipped++;
                continue;
            }

            var entry = new SiteEntry(row.TenantId, row.TenantSlug, row.PublicationVersion, SiteCacheKey.For(row.TenantId, normalized.Host, row.PublicationVersion));
            if (hosts.TryGetValue(normalized.Host, out var existing) && existing.TenantId != row.TenantId)
            {
                ambiguous.Add(normalized.Host); // mesmo host em dois tenants: ambiguidade, falha fechada (nenhum dos dois).
            }

            hosts[normalized.Host] = entry;
        }

        foreach (var host in ambiguous)
        {
            hosts.Remove(host);
        }

        lock (_gate)
        {
            Volatile.Write(ref _current, new SiteSnapshot(hosts, [.. data.Clients], time.GetUtcNow()));
        }

        return skipped + ambiguous.Count;
    }

    public void Clear()
    {
        lock (_gate)
        {
            Volatile.Write(ref _current, null);
        }
    }
}
