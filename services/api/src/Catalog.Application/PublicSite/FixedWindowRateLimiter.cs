using System.Collections.Concurrent;

namespace Catalog.Application.PublicSite;

/// <summary>
/// Limitador de janela fixa em memória (por máquina; contadores não são compartilhados entre instâncias).
/// Usa <see cref="TimeProvider"/>. Chaves limitadas por <c>maxKeys</c>: cheia após a varredura de vencidas, nega
/// chaves novas (falha fechada, a memória nunca cresce sem limite).
/// </summary>
public sealed class FixedWindowRateLimiter(TimeProvider time, int maxKeys = 100_000)
{
    private sealed class Counter
    {
        public long WindowId;
        public int Count;
    }

    private readonly ConcurrentDictionary<string, Counter> _counters = new(StringComparer.Ordinal);
    private long _lastSweepWindow = -1;
    private int _sweeps;

    /// <summary>Varreduras completas já feitas (diagnóstico e teste: no máximo uma por janela).</summary>
    public int SweepCount => Volatile.Read(ref _sweeps);

    public int KeyCount => _counters.Count;

    /// <summary>Conta uma ocorrência. <c>true</c> = dentro do limite; senão <paramref name="retryAfter"/> diz quando a janela vira.</summary>
    public bool TryAcquire(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var now = time.GetUtcNow().UtcTicks;
        var windowId = now / window.Ticks;
        retryAfter = TimeSpan.FromTicks(((windowId + 1) * window.Ticks) - now);

        if (!_counters.TryGetValue(key, out var counter))
        {
            if (_counters.Count >= maxKeys)
            {
                Sweep(windowId);
                if (_counters.Count >= maxKeys)
                {
                    return false;
                }
            }

            counter = _counters.GetOrAdd(key, _ => new Counter { WindowId = windowId });
        }

        lock (counter)
        {
            if (counter.WindowId != windowId)
            {
                counter.WindowId = windowId;
                counter.Count = 0;
            }

            if (counter.Count >= limit)
            {
                return false;
            }

            counter.Count++;
            return true;
        }
    }

    /// <summary>Varre chaves vencidas NO MÁXIMO uma vez por janela: com o limitador cheio, origens novas custam O(1), não O(n).</summary>
    private void Sweep(long windowId)
    {
        if (Interlocked.Exchange(ref _lastSweepWindow, windowId) == windowId)
        {
            return;
        }

        Interlocked.Increment(ref _sweeps);
        foreach (var (key, counter) in _counters)
        {
            if (counter.WindowId < windowId)
            {
                _counters.TryRemove(key, out _);
            }
        }
    }
}
