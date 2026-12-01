using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Catalog.Api.Http;
using Catalog.Application.PublicSite;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Serilog.Core;

namespace Catalog.IntegrationTests.PublicSite;

/// <summary>Fonte do snapshot com falha injetável e contador de cargas (decora a fonte real do banco).</summary>
public sealed class SwitchableSource(ITenantDirectorySource inner, bool hang = false) : ITenantDirectorySource
{
    private volatile bool _hang = hang;

    private int _loads;
    private volatile bool _fail;

    public bool Fail
    {
        get => _fail;
        set => _fail = value;
    }

    public int Loads => Volatile.Read(ref _loads);

    /// <summary>Carga que "pendura" (banco sem responder) até o teste soltar ou o timeout da carga cancelar.</summary>
    public bool Hang
    {
        get => _hang;
        set => _hang = value;
    }

    public async Task<DirectoryData> LoadAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _loads);
        while (_hang)
        {
            await Task.Delay(20, cancellationToken);
        }

        return Fail ? throw new InvalidOperationException("falha injetada pelo teste") : await inner.LoadAsync(cancellationToken);
    }
}

public sealed record PublicApiOptions
{
    public bool ListenerEnabled { get; init; } = true;

    public int RefreshSeconds { get; init; } = 30;

    public int MaxStalenessSeconds { get; init; } = 120;

    public bool HangInitialLoad { get; init; }

    public Dictionary<string, string> Extra { get; init; } = [];
}

/// <summary>
/// Uma "instância" da API contra o banco real: runtime via PgBouncer (como o Neon pooled), listener em conexão direta.
/// Relógio falso: a recarga periódica só dispara quando o teste avança o tempo.
/// </summary>
public sealed class PublicApiFactory(DatabaseFixture db, PublicApiOptions? options = null) : WebApplicationFactory<Program>
{
    private readonly PublicApiOptions _options = options ?? new PublicApiOptions();

    public CapturingSink Logs { get; } = new();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    public SwitchableSource? Source { get; private set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CatalogApp", db.AppConnectionString(Route.PgBouncer));
        builder.UseSetting("ConnectionStrings:CatalogAuth", db.ConnectionString("catalog_auth", Route.PgBouncer));
        builder.UseSetting("ConnectionStrings:CatalogAppDirect", db.AppConnectionString(Route.Direct));
        Catalog.IntegrationTests.Auth.AuthHarness.ApplyRequiredSecrets(builder);
        builder.UseSetting("TenantResolution:ListenerEnabled", _options.ListenerEnabled ? "true" : "false");
        builder.UseSetting("TenantResolution:RefreshInterval", TimeSpan.FromSeconds(_options.RefreshSeconds).ToString());
        builder.UseSetting("TenantResolution:MaxStaleness", TimeSpan.FromSeconds(_options.MaxStalenessSeconds).ToString());
        builder.UseSetting("TenantResolution:ReconnectInitialDelay", "00:00:00.100");
        builder.UseSetting("TenantResolution:ReloadRetryDelay", "00:00:00.100");
        // Relógio falso nunca avança sozinho: o debounce de recargas fica desligado por padrão (o teste de N5 liga).
        builder.UseSetting("TenantResolution:MinReloadInterval", "00:00:00");
        foreach (var (key, value) in _options.Extra)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<ILogEventSink>(Logs);
            services.AddSingleton<IEndpointContributor, TestEndpoints>();

            var original = services.Single(d => d.ServiceType == typeof(ITenantDirectorySource));
            services.Remove(original);
            services.AddSingleton<ITenantDirectorySource>(sp =>
            {
                Source = new SwitchableSource((ITenantDirectorySource)original.ImplementationFactory!(sp), _options.HangInitialLoad);
                return Source;
            });
        });
    }
}

/// <summary>Escritas de plataforma nos testes: como catalog_migrator (única role com escrita em tenant/tenant_domain na S2).</summary>
public static class PublicDb
{
    public sealed record Tenant(Guid Id, string Slug, string Host);

    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..Math.Min(40, prefix.Length + 9)];

    private static async Task ExecAsync(NpgsqlDataSource source, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = source.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Cria tenant + domínio (uma transação, como uma função definer da S5c faria). Via PgBouncer por padrão.</summary>
    public static async Task<Tenant> CreateTenantAsync(
        DatabaseFixture db,
        string tenantStatus = "active",
        string domainStatus = "verified",
        Route route = Route.PgBouncer,
        long publicationVersion = 1)
    {
        var slug = Unique("t");
        var host = $"{slug}.example.test";
        var id = Guid.NewGuid();
        await using var source = db.Source("catalog_migrator", route);
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var tenant = new NpgsqlCommand("INSERT INTO tenant (id, slug, display_name, status, publication_version) VALUES (@id, @slug, 'Loja', @status, @v)", connection, transaction))
        {
            tenant.Parameters.AddWithValue("id", id);
            tenant.Parameters.AddWithValue("slug", slug);
            tenant.Parameters.AddWithValue("status", tenantStatus);
            tenant.Parameters.AddWithValue("v", publicationVersion);
            await tenant.ExecuteNonQueryAsync();
        }

        await using (var domain = new NpgsqlCommand(
            "INSERT INTO tenant_domain (tenant_id, hostname, status, is_primary, verified_at) VALUES (@id, @host, @status, @primary, CASE WHEN @status = 'verified' THEN now() END)",
            connection, transaction))
        {
            domain.Parameters.AddWithValue("id", id);
            domain.Parameters.AddWithValue("host", host);
            domain.Parameters.AddWithValue("status", domainStatus);
            domain.Parameters.AddWithValue("primary", domainStatus == "verified");
            await domain.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return new Tenant(id, slug, host);
    }

    public static async Task SetTenantStatusAsync(DatabaseFixture db, Guid id, string status, Route route = Route.PgBouncer)
    {
        await using var source = db.Source("catalog_migrator", route);
        await ExecAsync(source, "UPDATE tenant SET status = @s WHERE id = @id", ("s", status), ("id", id));
    }

    public static async Task SetDomainStatusAsync(DatabaseFixture db, string host, string status, Route route = Route.PgBouncer)
    {
        await using var source = db.Source("catalog_migrator", route);
        await ExecAsync(
            source,
            "UPDATE tenant_domain SET status = @s, verified_at = CASE WHEN @s = 'verified' THEN now() ELSE verified_at END, is_primary = CASE WHEN @s = 'verified' THEN is_primary ELSE false END WHERE hostname = @h AND status <> 'removed'",
            ("s", status),
            ("h", host));
    }

    /// <summary>Insere um service_client (chave só em hash) e devolve a chave em texto, que só existe no teste.</summary>
    public static async Task<string> CreateServiceClientAsync(DatabaseFixture db, string? key = null, string? secondKey = null)
    {
        key ??= ServiceKeys.Generate();
        await using var source = db.Source("catalog_migrator", Route.Direct);
        await ExecAsync(
            source,
            "INSERT INTO service_client (name, environment, key_hash_1, key_hash_2) VALUES (@n, 'test', @h1, @h2)",
            ("n", Unique("storefront")),
            ("h1", ServiceKeys.Hash(key)),
            ("h2", secondKey is null ? null : ServiceKeys.Hash(secondKey)));
        return key;
    }
}

public static class Http
{
    public static async Task<HttpResponseMessage> SiteAsync(HttpClient client, string? key, string? host, Action<HttpRequestMessage>? tweak = null, string path = "/api/v1/public/site")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Service-Key", key);
        }

        if (host is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Catalog-Host", host);
        }

        tweak?.Invoke(request);
        return await client.SendAsync(request);
    }

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    /// <summary>Resposta normalizada para comparação: status, corpo sem traceId e cabeçalhos (sem Date).</summary>
    public static async Task<string> FingerprintAsync(HttpResponseMessage response)
    {
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        body.Remove("traceId");
        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(h => !string.Equals(h.Key, "Date", StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .Select(h => $"{h.Key}={string.Join('|', h.Value)}");
        return $"{(int)response.StatusCode}\n{body.ToJsonString()}\n{string.Join('\n', headers)}";
    }

    public static async Task<bool> UntilAsync(Func<Task<bool>> condition, TimeSpan timeout, int pollMs = 20)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(pollMs);
        }

        return await condition();
    }

    public static async Task<HttpStatusCode> StatusAsync(HttpClient client, string key, string host) =>
        (await SiteAsync(client, key, host)).StatusCode;
}

internal static class DbWait
{
    /// <summary>Espera o banco ficar quieto (cargas assíncronas do snapshot terminarem) antes de medir consultas.</summary>
    public static async Task QuiesceAsync(DatabaseFixture db)
    {
        var previous = -1L;
        for (var i = 0; i < 40; i++)
        {
            var current = await db.AppStatementCountAsync();
            if (current == previous)
            {
                return;
            }

            previous = current;
            await Task.Delay(300);
        }
    }
}
