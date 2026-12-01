using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Catalog.Api.Http;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Serilog.Core;

namespace Catalog.IntegrationTests.Auth;

public sealed record AuthApiOptions
{
    /// <summary>Anel do Data Protection = "ambiente" (chaves e chave-mestra próprias).</summary>
    public string Ring { get; init; } = "test-a";

    public string MasterKey { get; init; } = AuthKeys.Shared.Master;

    public string HmacKey { get; init; } = AuthKeys.Shared.Hmac;

    public string[] Origins { get; init; } = [AuthHarness.AdminOrigin];

    public Dictionary<string, string> Extra { get; init; } = [];

    /// <summary>Troca ou acrescenta serviços da instância (ex.: um enviador de e-mail que bloqueia).</summary>
    public Action<IServiceCollection>? Services { get; init; }
}

public sealed class AuthKeys
{
    public static AuthKeys Shared { get; } = new();

    public string Master { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public string Hmac { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}

/// <summary>Uma "instância" da API contra o banco real (runtime via PgBouncer), com relógio compartilhável entre instâncias.</summary>
public class AuthApiFactory(DatabaseFixture db, FakeTimeProvider? time = null, AuthApiOptions? options = null) : WebApplicationFactory<Program>
{
    private readonly AuthApiOptions _options = options ?? new AuthApiOptions();

    public CapturingSink Logs { get; } = new();

    public FakeTimeProvider Time { get; } = time ?? new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    public AuthApiOptions Options => _options;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CatalogApp", db.AppConnectionString(Route.PgBouncer));
        builder.UseSetting("ConnectionStrings:CatalogAuth", db.ConnectionString("catalog_auth", Route.PgBouncer));
        builder.UseSetting("TenantResolution:ListenerEnabled", "false");
        builder.UseSetting("Network:ClientIpHeader", AuthHarness.ClientIpHeader);
        builder.UseSetting("Network:AssumeHttps", "true"); // o servidor de teste fala http; em produção o TLS termina no proxy
        builder.UseSetting("Auth:IdentifierHmacKey", _options.HmacKey);
        builder.UseSetting("Auth:Reset:BaseUrl", AuthHarness.ResetBaseUrl);
        builder.UseSetting("DataProtection:Ring", _options.Ring);
        builder.UseSetting("DataProtection:MasterKey", _options.MasterKey);
        for (var i = 0; i < _options.Origins.Length; i++)
        {
            builder.UseSetting($"Cors:AllowedOrigins:{i}", _options.Origins[i]);
        }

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
            _options.Services?.Invoke(services);
        });
    }
}

/// <summary>Corpos da S5a (JSON em camelCase pelo JsonContent). Records, e não objetos anônimos, só para o scan de segredos do CI não confundir campo de teste com credencial.</summary>
public sealed record PasswordBody(string Password);

public sealed record ProofBody(string? Password, string? Code);

public sealed record CodeBody(string? Code);

public sealed record ResetConfirmBody(Guid? UserId, string? Token, string? NewPassword);

/// <summary>Corpo do login (JSON em camelCase pelo JsonContent).</summary>
public sealed record LoginBody(string Email, string Password);

public static class AuthHarness
{
    /// <summary>Segredos efêmeros de autenticação (S3): com banco configurado a API EXIGE a chave HMAC e o anel/chave-mestra do Data Protection.</summary>
    public static void ApplyRequiredSecrets(IWebHostBuilder builder, string ring = "test-a")
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("Auth:IdentifierHmacKey", AuthKeys.Shared.Hmac);
        builder.UseSetting("Auth:Reset:BaseUrl", ResetBaseUrl);
        builder.UseSetting("DataProtection:Ring", ring);
        builder.UseSetting("DataProtection:MasterKey", AuthKeys.Shared.Master);
    }

    public const string AdminOrigin = "https://admin.plataforma.test";
    public const string ResetBaseUrl = "https://admin.plataforma.test";
    public const string ClientIpHeader = "X-Test-Client-Ip";
    public const string Senha = "Correct-Horse-Battery-9";

    public static string NewEmail() => $"user{Guid.NewGuid():N}@example.test";

    public static string NewIp() => $"10.{Random.Shared.Next(1, 250)}.{Random.Shared.Next(1, 250)}.{Random.Shared.Next(1, 250)}";

    /// <summary>Cria usuário confirmado pela mesma rota da CLI (política de senha, hasher de 220.000).</summary>
    public static async Task<Guid> CreateUserAsync(AuthApiFactory factory, string email, string senha = Senha, bool isOperator = false)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<UserProvisioningService>().CreateConfirmedAsync(email, senha, isOperator, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    public static async Task ExecAsync(DatabaseFixture db, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    public static async Task<T?> ScalarAsync<T>(DatabaseFixture db, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var value1 = await command.ExecuteScalarAsync();
        return value1 is null or DBNull ? default : (T)value1;
    }

    public static byte[] Hmac(string key, string normalizedEmail) =>
        HMACSHA256.HashData(Convert.FromBase64String(key), System.Text.Encoding.UTF8.GetBytes(normalizedEmail));
}

/// <summary>
/// Navegador de mentira: guarda cookies à mão (o servidor de teste fala http, então o container de cookies do HttpClient
/// nunca enviaria cookies <c>Secure</c>), e lê o <c>Set-Cookie</c> CRU. Cabeçalhos de um navegador same-site por padrão.
/// </summary>
public sealed class Browser(HttpClient http, string? ip = null)
{
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public string Ip { get; set; } = ip ?? AuthHarness.NewIp();

    public string? Origin { get; set; } = AuthHarness.AdminOrigin;

    public string? FetchSite { get; set; } = "same-site";

    public string? CsrfToken { get; set; }

    public IReadOnlyDictionary<string, string> Cookies => _cookies;

    public List<string> LastSetCookies { get; private set; } = [];

    public HttpClient Http => http;

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, bool withCsrf = true, Action<HttpRequestMessage>? tweak = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.TryAddWithoutValidation(AuthHarness.ClientIpHeader, Ip);
        if (Origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", Origin);
        }

        if (FetchSite is not null)
        {
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", FetchSite);
        }

        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation(CsrfMiddleware.HeaderName, CsrfToken);
        }

        if (_cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        tweak?.Invoke(request);
        var response = await http.SendAsync(request);
        Absorb(response);
        return response;
    }

    private void Absorb(HttpResponseMessage response)
    {
        LastSetCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? [.. values] : [];
        foreach (var raw in LastSetCookies)
        {
            var first = raw.Split(';', 2)[0];
            var eq = first.IndexOf('=', StringComparison.Ordinal);
            var name = first[..eq];
            var value = first[(eq + 1)..];
            if (value.Length == 0 || raw.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
            {
                _cookies.Remove(name);
            }
            else
            {
                _cookies[name] = value;
            }
        }
    }

    public async Task<string> FetchCsrfAsync()
    {
        var response = await SendAsync(HttpMethod.Get, "/api/v1/session/csrf", withCsrf: false);
        response.EnsureSuccessStatusCode();
        CsrfToken = (string)(await Json(response))["requestToken"]!;
        return CsrfToken;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string senha = AuthHarness.Senha)
    {
        if (CsrfToken is null)
        {
            await FetchCsrfAsync();
        }

        var response = await SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody(email, senha));
        if (response.StatusCode == HttpStatusCode.OK)
        {
            CsrfToken = (string)(await Json(response))["requestToken"]!;
        }

        return response;
    }

    /// <summary>Reautenticação por senha (5 min) para ação sensível.</summary>
    public Task<HttpResponseMessage> ReauthAsync(string senha = AuthHarness.Senha) =>
        SendAsync(HttpMethod.Post, "/api/v1/session/reauth", new PasswordBody(senha));

    public Task<HttpResponseMessage> SessionAsync() => SendAsync(HttpMethod.Get, "/api/v1/session");

    public async Task<HttpStatusCode> SessionStatusAsync() => (await SessionAsync()).StatusCode;

    /// <summary>Cópia do que um atacante com o cookie roubado teria.</summary>
    public Browser CloneWithCookies(HttpClient other)
    {
        var copy = new Browser(other, Ip) { Origin = Origin, FetchSite = FetchSite, CsrfToken = CsrfToken };
        foreach (var (name, value) in _cookies)
        {
            copy._cookies[name] = value;
        }

        return copy;
    }

    public static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    public static async Task<string> ErrorCodeAsync(HttpResponseMessage response) => (string)(await Json(response))["errorCode"]!;
}
