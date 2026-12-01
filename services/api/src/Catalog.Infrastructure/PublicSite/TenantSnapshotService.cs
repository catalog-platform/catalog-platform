using System.ComponentModel.DataAnnotations;
using System.Threading.Channels;
using Catalog.Application.PublicSite;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.Infrastructure.PublicSite;

public sealed class TenantResolutionOptions
{
    public const string SectionName = "TenantResolution";

    /// <summary>Recarga completa do snapshot (ADR c: 30-60 s). Teto do atraso se um NOTIFY se perder.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Snapshot mais velho que isto deixa de ser servido (503): recargas falhando não podem manter dado velho.</summary>
    public TimeSpan MaxStaleness { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>LISTEN/NOTIFY ligado. Exige <c>ConnectionStrings:CatalogAppDirect</c> (nunca o endpoint pooled).</summary>
    public bool ListenerEnabled { get; set; } = true;

    [Range(typeof(TimeSpan), "00:00:00.050", "00:01:00")]
    public TimeSpan ReconnectInitialDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    [Range(typeof(TimeSpan), "00:00:00.050", "00:05:00")]
    public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Espera real entre tentativas de recarga que falharam (I/O, não relógio de negócio).</summary>
    public TimeSpan ReloadRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Intervalo mínimo entre recargas disparadas por NOTIFY (debounce final): uma rajada de mudanças vira uma recarga
    /// extra, não N. A primeira recarga após um período quieto é imediata, então o aceite de purge segue em ≤ 1 s.
    /// </summary>
    public TimeSpan MinReloadInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Teto de cada carga (inicial e recargas): banco pendurado não trava a partida nem o laço de recarga.</summary>
    public TimeSpan LoadTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public static bool IsValid(TenantResolutionOptions o) =>
        o.RefreshInterval >= TimeSpan.FromSeconds(5) && o.RefreshInterval <= TimeSpan.FromSeconds(60)
        && o.MaxStaleness >= o.RefreshInterval && o.MaxStaleness <= TimeSpan.FromMinutes(5)
        && o.MinReloadInterval >= TimeSpan.Zero && o.MinReloadInterval <= TimeSpan.FromMilliseconds(500)
        && o.LoadTimeout >= TimeSpan.FromMilliseconds(100) && o.LoadTimeout <= TimeSpan.FromSeconds(60);
}

/// <summary>
/// Mantém o snapshot: carga inicial ANTES de aceitar tráfego, recarga periódica (TimeProvider), purga por
/// LISTEN/NOTIFY em conexão DIRETA e, a cada reconexão do listener, limpa e recarrega (ADR c, I6).
/// </summary>
public sealed class TenantSnapshotService(
    TenantSnapshotStore store,
    ITenantDirectorySource source,
    IOptions<TenantResolutionOptions> options,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<TenantSnapshotService> logger,
    TenantChangeBroadcaster? broadcaster = null) : IHostedService, IDisposable
{
    public const string NotifyChannel = "tenant_changed";

    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _tasks = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString(DatabaseConnectionNames.App)))
        {
            logger.LogWarning("Banco não configurado: snapshot de resolução de tenant não carrega; /api/v1/public/site responde 503.");
            return;
        }

        // Carga inicial antes de o servidor aceitar requisições (hosted services iniciam antes do Kestrel).
        try
        {
            await ReloadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Falha na carga inicial do snapshot de resolução de tenant; tentará de novo.");
            Request();
        }

        var o = options.Value;
        _tasks.Add(Task.Run(() => ReloadLoopAsync(_stop.Token), CancellationToken.None));
        _tasks.Add(Task.Run(() => TimerLoopAsync(o.RefreshInterval, _stop.Token), CancellationToken.None));
        if (o.ListenerEnabled)
        {
            var direct = configuration.GetConnectionString(DatabaseConnectionNames.AppDirect);
            if (string.IsNullOrWhiteSpace(direct))
            {
                logger.LogWarning("ConnectionStrings:CatalogAppDirect ausente: NOTIFY desligado; só a recarga periódica vale.");
            }
            else
            {
                _tasks.Add(Task.Run(() => ListenLoopAsync(direct, _stop.Token), CancellationToken.None));
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // O host pode parar um serviço já descartado pelo contêiner de DI (ordem de descarte não garantida): idempotente.
        try
        {
            await _stop.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        var all = Task.WhenAll(_tasks.ToArray());
        await Task.WhenAny(all, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // já descartado
        }

        _stop.Dispose();
    }

    /// <summary>Agenda uma recarga (coalescida: várias chamadas = uma recarga).</summary>
    public void Request() => _wake.Writer.TryWrite(true);

    private long _lastReloadStamp;
    private volatile bool _hasReloaded;

    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _lastReloadStamp, time.GetTimestamp());
        _hasReloaded = true;
        // Se chegou NOTIFY durante a leitura, o dado lido pode ser anterior à mudança: repete.
        long generation;
        do
        {
            generation = store.Generation;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Value.LoadTimeout);
            var data = await source.LoadAsync(timeout.Token).ConfigureAwait(false);
            var skipped = store.Replace(data);
            if (skipped > 0)
            {
                logger.LogError("Snapshot: {Skipped} domínio(s) ignorado(s) por host inválido ou ambíguo entre tenants.", skipped);
            }
        }
        while (generation != store.Generation);
    }

    private async Task TimerLoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                Request();
            }
        }
        catch (OperationCanceledException)
        {
            // parada normal
        }
    }

    private async Task ReloadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var _ in _wake.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                // Debounce final: no mínimo MinReloadInterval entre o início de duas recargas. Pedidos que chegam
                // durante a espera já estão coalescidos no canal (capacidade 1) e valem uma só recarga.
                var wait = _hasReloaded ? options.Value.MinReloadInterval - time.GetElapsedTime(Volatile.Read(ref _lastReloadStamp)) : TimeSpan.Zero;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
                }

                try
                {
                    await ReloadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Falha ao recarregar o snapshot; o dado atual vale até MaxStaleness.");
                    await Task.Delay(options.Value.ReloadRetryDelay, TimeProvider.System, cancellationToken).ConfigureAwait(false);
                    Request();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // parada normal
        }
    }

    private async Task ListenLoopAsync(string directConnectionString, CancellationToken cancellationToken)
    {
        var o = options.Value;
        var builder = new NpgsqlConnectionStringBuilder(directConnectionString)
        {
            Pooling = false,
            KeepAlive = 30,
            ApplicationName = "catalog-notify-listener",
        };
        var firstAttempt = true;
        var delay = o.ReconnectInitialDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            var clearOnConnect = !firstAttempt;
            firstAttempt = false;
            try
            {
                await using var connection = new NpgsqlConnection(builder.ConnectionString);
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                connection.Notification += OnNotification;
                await using (var listen = new NpgsqlCommand($"LISTEN {NotifyChannel}", connection))
                {
                    await listen.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                delay = o.ReconnectInitialDelay;

                // Reconexão: o que foi notificado enquanto o listener estava fora se perdeu. Limpa TUDO e recarrega
                // (fail-closed: até recarregar, o endpoint responde 503 em vez de servir dado possivelmente velho).
                if (clearOnConnect)
                {
                    store.Clear();
                    logger.LogWarning("Listener de NOTIFY reconectado: snapshot limpo e recarregando.");
                }

                // Reconexão e primeira conexão: o que mudou enquanto o listener estava fora se perdeu; o cache de membership também cai.
                broadcaster?.Publish();

                store.BumpGeneration();
                Request();

                while (!cancellationToken.IsCancellationRequested)
                {
                    await connection.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Listener de NOTIFY caiu; reconectando.");
            }

            try
            {
                await Task.Delay(delay, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, o.ReconnectMaxDelay.Ticks));
        }
    }

    private void OnNotification(object sender, NpgsqlNotificationEventArgs e)
    {
        if (!string.Equals(e.Channel, NotifyChannel, StringComparison.Ordinal))
        {
            return;
        }

        // O payload ({"tenantId","hosts"} ou {"all":true}) NÃO é interpretado de propósito: a recarga completa é atômica,
        // barata (milhares de linhas) e evita o "pisca 404" de purgar um site que só mudou de versão. O payload serve
        // a diagnóstico e a futuros consumidores de outro cache (membership/grants, S4/S5). Bump faz uma carga em
        // andamento (que pode ter lido antes do commit) ser refeita.
        // O cache de membership (S4) cai em QUALQUER notificação (barato: cache pequeno, TTL 60 s).
        if (TryReadMembershipTenant(e.Payload, out var membershipTenant))
        {
            broadcaster?.PublishTenant(membershipTenant); // S5b: só o tenant afetado perde o cache de membership
        }
        else
        {
            broadcaster?.Publish();
        }

        if (IsMembershipOnly(e.Payload))
        {
            return; // membership não muda host nem cliente de serviço: não há snapshot a recarregar
        }

        store.BumpGeneration();
        Request();
    }

    /// <summary>Lê o <c>tenantId</c> de um payload <c>kind=membership</c>. Qualquer outra forma (ou sem tenantId válido) devolve falso e o chamador purga TUDO (fail-safe).</summary>
    public static bool TryReadMembershipTenant(string? payload, out Guid tenantId)
    {
        tenantId = Guid.Empty;
        if (!IsMembershipOnly(payload))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(payload!);
            return document.RootElement.TryGetProperty("tenantId", out var id)
                && id.ValueKind == System.Text.Json.JsonValueKind.String
                && Guid.TryParse(id.GetString(), out tenantId)
                && tenantId != Guid.Empty;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>Payload do trigger de tenant_membership: <c>{"tenantId":..,"hosts":[],"kind":"membership"}</c>. Qualquer outra forma (ou JSON ilegível) recarrega.</summary>
    public static bool IsMembershipOnly(string? payload)
    {
        if (string.IsNullOrEmpty(payload))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("kind", out var kind)
                && kind.ValueKind == System.Text.Json.JsonValueKind.String
                && kind.GetString() == "membership";
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
