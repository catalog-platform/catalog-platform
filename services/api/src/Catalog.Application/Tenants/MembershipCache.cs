using System.Collections.Concurrent;

namespace Catalog.Application.Tenants;

/// <summary>
/// Aviso de "algo de tenant/membership mudou" (NOTIFY <c>tenant_changed</c>, reconexão do listener ou escrita local).
/// Quem guarda cache de decisão se inscreve e descarta tudo (ADR c: o purge cobre também o cache de membership).
/// </summary>
public sealed class TenantChangeBroadcaster
{
    public event Action? Changed;

    /// <summary>Mudança restrita a UM tenant (NOTIFY de membership com <c>tenantId</c>, ou escrita local de membros): os demais tenants mantêm o cache.</summary>
    public event Action<Guid>? TenantChanged;

    public void Publish() => Changed?.Invoke();

    public void PublishTenant(Guid tenantId) => TenantChanged?.Invoke(tenantId);
}

/// <summary>
/// Cache da decisão de membership por (tenant, usuário), TTL ≤ 60 s com <see cref="TimeProvider"/> e purga total por
/// <see cref="TenantChangeBroadcaster"/>. Guarda também a NEGATIVA (membership removida/tenant suspenso): quem mantém um ticket
/// antigo não vira consulta ao banco por requisição. Uma purga durante uma carga em andamento descarta o resultado dessa carga.
/// </summary>
public sealed class MembershipCache : IDisposable
{
    private const int MaxEntries = 100_000;

    private readonly IMembershipSource _source;
    private readonly TimeProvider _time;
    private readonly TimeSpan _ttl;
    private readonly TenantChangeBroadcaster _broadcaster;
    private readonly ConcurrentDictionary<(Guid Tenant, Guid User), Entry> _entries = new();
    private readonly Lock _gate = new();
    private long _generation;

    public MembershipCache(IMembershipSource source, TimeProvider time, MembershipCacheOptions options, TenantChangeBroadcaster broadcaster)
    {
        ArgumentNullException.ThrowIfNull(options);
        _source = source;
        _time = time;
        _ttl = options.CacheTtl;
        _broadcaster = broadcaster;
        _broadcaster.Changed += PurgeAll;
        _broadcaster.TenantChanged += PurgeTenant;
    }

    public int Count => _entries.Count;

    public async ValueTask<MembershipDecision> GetAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        var key = (tenantId, userId);
        var now = _time.GetUtcNow();
        if (_entries.TryGetValue(key, out var entry) && now - entry.LoadedAt < _ttl)
        {
            return entry.Decision;
        }

        long generation;
        lock (_gate)
        {
            generation = _generation;
        }

        var decision = await _source.LoadAsync(tenantId, userId, cancellationToken).ConfigureAwait(false);
        lock (_gate) // checagem de geracao + escrita atomicas em relacao a PurgeAll: nenhuma entrada velha sobrevive a uma purga
        {
            if (generation == _generation)
            {
                if (_entries.Count >= MaxEntries)
                {
                    _entries.Clear();
                }

                _entries[key] = new Entry(decision, _time.GetUtcNow());
            }
        }

        return decision;
    }

    public void PurgeAll()
    {
        lock (_gate)
        {
            _generation++;
            _entries.Clear();
        }
    }

    /// <summary>Descarta só as entradas do tenant. A geração sobe: nenhuma carga em andamento (de qualquer tenant) grava resultado lido antes da purga.</summary>
    public void PurgeTenant(Guid tenantId)
    {
        lock (_gate)
        {
            _generation++;
            foreach (var key in _entries.Keys.Where(k => k.Tenant == tenantId).ToArray())
            {
                _entries.TryRemove(key, out _);
            }
        }
    }

    public void Dispose()
    {
        _broadcaster.Changed -= PurgeAll;
        _broadcaster.TenantChanged -= PurgeTenant;
    }

    private sealed record Entry(MembershipDecision Decision, DateTimeOffset LoadedAt);
}
