using System.Net;
using Catalog.Cli;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S3: CSRF em três camadas (T18), CORS por allowlist, cabeçalhos, Data Protection por ambiente e CLI.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class CsrfCorsAndKeysTests(DatabaseFixture db)
{
    private const string Evil = "https://evil.plataforma.test"; // mesmo domínio registrável (same-site), fora da allowlist
    private static readonly WebApplicationFactoryClientOptions NoCookies = new() { HandleCookies = false, AllowAutoRedirect = false };

    private static Browser NewBrowser(AuthApiFactory factory) => new(factory.CreateClient(NoCookies));

    private static async Task<(AuthApiFactory Factory, Browser Browser, string Email)> LoggedInAsync(DatabaseFixture db)
    {
        var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);
        return (factory, browser, email);
    }

    // ---- camada 3: token antiforgery ----

    [Fact]
    public async Task Login_sem_X_XSRF_TOKEN_devolve_403_CSRF_INVALID()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync(); // tem o cookie, mas NÃO manda o cabeçalho

        var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody(email, AuthHarness.Senha), withCsrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(response));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Login_com_token_forjado_ou_sem_cookie_antiforgery_devolve_403_CSRF_INVALID()
    {
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync();
        browser.CsrfToken = new string('x', 40);
        var forged = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody("a@b.test", "x"));
        Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(forged));

        var stranger = NewBrowser(factory);
        var token = await browser.FetchCsrfAsync();
        stranger.CsrfToken = token; // token de outro navegador, sem o cookie correspondente
        var crossed = await stranger.SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody("a@b.test", "x"));
        Assert.Equal(HttpStatusCode.Forbidden, crossed.StatusCode);
        Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(crossed));
    }

    [Fact]
    public async Task Mutacao_autenticada_sem_token_devolve_403_e_o_token_e_regenerado_apos_login_e_logout()
    {
        var (factory, browser, _) = await LoggedInAsync(db);
        await using var _f = factory;

        var withoutToken = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/logout-all", withCsrf: false);
        Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(withoutToken));
        Assert.Equal(HttpStatusCode.OK, await browser.SessionStatusAsync()); // nada aconteceu

        // O token anônimo de antes do login não vale para a identidade autenticada (regenerado após o login).
        var fresh = NewBrowser(factory);
        var anonymousToken = await fresh.FetchCsrfAsync();
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var login = await fresh.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.NotEqual(anonymousToken, fresh.CsrfToken);
        var stale = await fresh.SendAsync(HttpMethod.Post, "/api/v1/session/logout", withCsrf: false, tweak: r => r.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", anonymousToken));
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(stale));

        // Logout devolve token novo (anônimo); o do usuário autenticado deixa de valer.
        var authenticatedToken = fresh.CsrfToken!;
        var logout = await fresh.SendAsync(HttpMethod.Post, "/api/v1/session/logout");
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        var anon = await Browser.Json(logout);
        fresh.CsrfToken = (string)anon["requestToken"]!;
        Assert.NotEqual(authenticatedToken, fresh.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, (await fresh.LoginAsync(email)).StatusCode); // o token novo (anônimo) serve para o próximo login
    }

    [Fact]
    public async Task Leituras_GET_nao_exigem_token()
    {
        var (factory, browser, _) = await LoggedInAsync(db);
        await using var _f = factory;
        browser.CsrfToken = null;

        Assert.Equal(HttpStatusCode.OK, await browser.SessionStatusAsync());
    }

    // ---- camada 2: Origin / Sec-Fetch-Site ----

    [Theory]
    [InlineData("null", "same-site", "Origin: null")]
    [InlineData("null", null, "Origin: null sem Sec-Fetch-Site")]
    [InlineData(null, null, "sem Origin e sem Sec-Fetch-Site")]
    [InlineData(null, "same-site", "sem Origin, same-site")]
    [InlineData(null, "cross-site", "sem Origin, cross-site")]
    [InlineData(AuthHarness.AdminOrigin, "cross-site", "Origin da allowlist com Sec-Fetch-Site cross-site (divergentes)")]
    [InlineData(AuthHarness.AdminOrigin, "none", "Sec-Fetch-Site none")]
    [InlineData(Evil, "same-site", "subdomínio hostil do mesmo site")]
    [InlineData("https://outra-loja.example.test", "cross-site", "Origin de outro tenant/domínio")]
    [InlineData("https://admin.plataforma.test:8443", "same-site", "porta diferente não é a mesma origem")]
    [InlineData("HTTPS://ADMIN.PLATAFORMA.TEST", "same-site", "caixa diferente não casa (comparação exata)")]
    public async Task Mutacao_com_origem_nao_permitida_devolve_403_ORIGIN_NOT_ALLOWED_inclusive_no_login(string? origin, string? fetchSite, string why)
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync();
        browser.Origin = origin;
        browser.FetchSite = fetchSite;

        var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody(email, AuthHarness.Senha));

        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, why);
        Assert.Equal("ORIGIN_NOT_ALLOWED", await Browser.ErrorCodeAsync(response));
        if (origin is not AuthHarness.AdminOrigin)
        {
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"), why); // origem fora da lista nunca ganha ACAO
        }
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(AuthHarness.AdminOrigin, "same-site")]
    [InlineData(AuthHarness.AdminOrigin, null)]
    [InlineData(AuthHarness.AdminOrigin, "same-origin")]
    [InlineData(null, "same-origin")]
    public async Task Mutacao_com_Origin_na_allowlist_ou_same_origin_funciona(string? origin, string? fetchSite)
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync();
        browser.Origin = origin;
        browser.FetchSite = fetchSite;

        var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody(email, AuthHarness.Senha));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (origin is not null)
        {
            Assert.Equal(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single()); // CORS reflete só origem da lista
            Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        }
    }

    [Fact]
    public async Task Origin_duplicado_e_negado()
    {
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync();

        var response = await browser.SendAsync(
            HttpMethod.Post, "/api/v1/session/login", new LoginBody("a@b.test", "x"),
            tweak: r => r.Headers.TryAddWithoutValidation("Origin", Evil)); // soma-se ao Origin padrão: dois valores

        Assert.Equal("ORIGIN_NOT_ALLOWED", await Browser.ErrorCodeAsync(response));
    }

    // ---- CORS ----

    [Fact]
    public async Task Preflight_de_origem_fora_da_lista_nao_recebe_Access_Control_Allow()
    {
        await using var factory = new AuthApiFactory(db);
        var client = factory.CreateClient(NoCookies);

        using var evil = Preflight(Evil);
        var denied = await client.SendAsync(evil);
        Assert.DoesNotContain(denied.Headers, h => h.Key.StartsWith("Access-Control-Allow", StringComparison.OrdinalIgnoreCase));

        using var nullOrigin = Preflight("null");
        var deniedNull = await client.SendAsync(nullOrigin);
        Assert.DoesNotContain(deniedNull.Headers, h => h.Key.StartsWith("Access-Control-Allow", StringComparison.OrdinalIgnoreCase));

        using var good = Preflight(AuthHarness.AdminOrigin);
        var allowed = await client.SendAsync(good);
        Assert.Equal(AuthHarness.AdminOrigin, allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", allowed.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("x-xsrf-token", string.Join(',', allowed.Headers.GetValues("Access-Control-Allow-Headers")), StringComparison.OrdinalIgnoreCase);
    }

    private static HttpRequestMessage Preflight(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/session/login");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type,x-xsrf-token");
        return request;
    }

    [Fact]
    public async Task Allowlist_de_CORS_do_appsettings_nao_tem_curinga_e_host_com_curinga_nao_sobe()
    {
        var appsettings = await File.ReadAllTextAsync(Path.Combine(RepoPaths.ApiRoot(), "src", "Catalog.Api", "appsettings.json"));
        Assert.DoesNotContain("*", System.Text.Json.JsonDocument.Parse(appsettings).RootElement.GetProperty("Cors").GetRawText(), StringComparison.Ordinal);

        foreach (var bad in new[] { "*", "https://*.plataforma.test", "https://admin.plataforma.test/", "https://admin.plataforma.test/x", "null" })
        {
            await using var factory = new AuthApiFactory(db, options: new AuthApiOptions { Origins = [bad] });
            Assert.ThrowsAny<Exception>(() => factory.CreateClient()); // falha fechada na partida
        }
    }

    // ---- cabeçalhos ----

    [Fact]
    public async Task Respostas_autenticadas_e_de_sessao_levam_Cache_Control_private_no_store()
    {
        var (factory, browser, _) = await LoggedInAsync(db);
        await using var _f = factory;

        foreach (var response in new[]
        {
            await browser.SessionAsync(),
            await browser.SendAsync(HttpMethod.Get, "/api/v1/session/csrf", withCsrf: false),
            await NewBrowser(factory).SessionAsync(), // 401 anônimo da rota de sessão
            await NewBrowser(factory).SendAsync(HttpMethod.Post, "/api/v1/session/login", new LoginBody("a@b.test", "x"), withCsrf: false), // 403
        })
        {
            Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true }, $"Cache-Control era '{response.Headers.CacheControl}' em {response.RequestMessage!.RequestUri!.AbsolutePath}");
        }
    }

    // ---- Data Protection ----

    [Fact]
    public async Task Ticket_da_instancia_1_e_aceito_pela_2_e_rejeitado_por_outro_ambiente()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        await using var one = new AuthApiFactory(db, time);
        await using var two = new AuthApiFactory(db, time);
        await using var otherEnvironment = new AuthApiFactory(db, time, new AuthApiOptions
        {
            Ring = "test-b",
            MasterKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
        });
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(one, email);
        var browser = NewBrowser(one);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);

        var onTwo = browser.CloneWithCookies(two.CreateClient(NoCookies));
        Assert.Equal(HttpStatusCode.OK, await onTwo.SessionStatusAsync());

        var onOther = browser.CloneWithCookies(otherEnvironment.CreateClient(NoCookies));
        var rejected = await onOther.SessionAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(rejected));
    }

    [Fact]
    public async Task Chaves_do_anel_ficam_no_banco_cifradas_e_cada_ambiente_tem_o_proprio_prefixo()
    {
        await using var one = new AuthApiFactory(db, options: new AuthApiOptions { Ring = "test-c" });
        await using var other = new AuthApiFactory(db, options: new AuthApiOptions
        {
            Ring = "test-d",
            MasterKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
        });
        await NewBrowser(one).FetchCsrfAsync(); // força o anel a nascer (antiforgery usa o Data Protection)
        await NewBrowser(other).FetchCsrfAsync();

        foreach (var ring in new[] { "test-c", "test-d" })
        {
            var rows = await RowsAsync(ring + "/");
            Assert.NotEmpty(rows);
            Assert.All(rows, xml =>
            {
                Assert.Contains("masterKeyEncrypted", xml, StringComparison.Ordinal);
                Assert.DoesNotContain("</masterKey>", xml, StringComparison.Ordinal); // a chave em claro não está gravada
            });
        }

        // O anel de um ambiente não aparece no outro.
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM data_protection_key WHERE starts_with(friendly_name, 'test-c/') AND starts_with(friendly_name, 'test-d/')"));
    }

    private async Task<List<string>> RowsAsync(string prefix)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT xml FROM data_protection_key WHERE starts_with(friendly_name, @p)");
        command.Parameters.AddWithValue("p", prefix);
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<string>();
        while (await reader.ReadAsync())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    [Fact]
    public async Task Host_sem_banco_sobe_sem_ler_o_anel_do_Data_Protection()
    {
        // Guarda da remoção do serviço de partida do Data Protection (feita por nome de tipo): se um update do framework o
        // renomear, o host sem banco passa a registrar erro de leitura do anel e este teste quebra.
        await using var factory = new CatalogApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.DoesNotContain("key ring", factory.Logs.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Toda_mutacao_do_host_esta_sob_api_v1_ou_no_prefixo_de_teste_e_portanto_passa_pelo_CSRF()
    {
        await using var factory = new AuthApiFactory(db);
        _ = factory.CreateClient();
        var routes = factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>();
        var mutating = routes
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods.Any(m => m is not ("GET" or "HEAD" or "OPTIONS")) == true)
            .Select(e => e.RoutePattern.RawText!)
            .ToArray();

        Assert.Contains("/api/v1/session/login", mutating);
        Assert.All(mutating, p => Assert.True(
            p.StartsWith("/api/v1/", StringComparison.Ordinal) || p.StartsWith("/__test/", StringComparison.Ordinal), $"mutação fora de /api/v1: {p}"));
    }

    // ---- CLI ----

    private IConfiguration CliConfig() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:CatalogAuth"] = db.ConnectionString("catalog_auth", Catalog.IntegrationTests.Database.Route.Direct),
        ["Auth:IdentifierHmacKey"] = AuthKeys.Shared.Hmac,
    }).Build();

    [Fact]
    public async Task CLI_cria_usuario_confirmado_com_senha_por_stdin_pela_politica_e_sem_vazar_a_senha()
    {
        var email = AuthHarness.NewEmail();
        const string senha = "Cli-Created-Pass-4242";
        using var output = new StringWriter();
        using var error = new StringWriter();

        var code = await CliApp.RunAsync(["create-user", "--email", email, "--operator"], new StringReader(senha + "\n"), output, error, CliConfig(), inputRedirected: true, CancellationToken.None);

        Assert.Equal(0, code);
        Assert.DoesNotContain(senha, output.ToString() + error.ToString(), StringComparison.Ordinal);
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT email_confirmed FROM app_user WHERE email_normalized = @e", ("e", email)));
        Assert.Equal("operator", await AuthHarness.ScalarAsync<string>(db, "SELECT platform_role FROM app_user WHERE email_normalized = @e", ("e", email)));
        var hash = await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE email_normalized = @e", ("e", email));
        Assert.Equal(220_000, SessionCookieAndExpiryTests.Iterations(hash!));

        // Operador criado pela CLI NÃO ganha sessão só com a senha (MFA obrigatório, S5a): AUTH_MFA_REQUIRED e nenhum cookie de sessão.
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory);
        var login = await browser.LoginAsync(email, senha);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(login));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));

        // Usuário comum criado pela CLI entra normalmente com a mesma política.
        var comum = AuthHarness.NewEmail();
        Assert.Equal(0, await CliApp.RunAsync(["create-user", "--email", comum], new StringReader(senha + Environment.NewLine), output, error, CliConfig(), true, CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(comum, senha)).StatusCode);
    }

    [Fact]
    public async Task CLI_recusa_senha_fraca_senha_por_argumento_e_email_repetido()
    {
        var email = AuthHarness.NewEmail();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var weak = await CliApp.RunAsync(["create-user", "--email", email], new StringReader("curta\n"), output, error, CliConfig(), true, CancellationToken.None);
        Assert.Equal(1, weak);
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM app_user WHERE email_normalized = @e", ("e", email)));

        using var error2 = new StringWriter();
        var viaArgument = await CliApp.RunAsync(["create-user", "--email", email, "--password", "SENTINEL-ARG-PASS-123"], new StringReader("x\n"), output, error2, CliConfig(), true, CancellationToken.None);
        Assert.Equal(2, viaArgument);
        Assert.DoesNotContain("SENTINEL-ARG-PASS", error2.ToString() + output, StringComparison.Ordinal); // a senha por argumento nem é ecoada

        const string senha = "Cli-Created-Pass-4242";
        Assert.Equal(0, await CliApp.RunAsync(["create-user", "--email", email], new StringReader(senha + "\n"), output, error, CliConfig(), true, CancellationToken.None));
        Assert.Equal(1, await CliApp.RunAsync(["create-user", "--email", email.ToUpperInvariant()], new StringReader(senha + "\n"), output, error, CliConfig(), true, CancellationToken.None));
    }
}
