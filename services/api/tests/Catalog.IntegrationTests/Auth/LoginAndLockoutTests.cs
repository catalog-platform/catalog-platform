using System.Net;
using System.Security.Cryptography;
using System.Text;
using Catalog.Application.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Time.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S3: anti-enumeração (T11), lockout por identifier_hash entre instâncias (T21), rate limit por IP e trilha auth_event.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class LoginAndLockoutTests(DatabaseFixture db)
{
    private static readonly WebApplicationFactoryClientOptions NoCookies = new() { HandleCookies = false, AllowAutoRedirect = false };

    private static Browser NewBrowser(AuthApiFactory factory, string? ip = null) => new(factory.CreateClient(NoCookies), ip);

    // IP novo a cada tentativa por padrão (o limite por IP e o par identificador+IP não interferem); com `ip` fixo, as tentativas se somam no PAR.
    private static async Task<HttpResponseMessage> FailAsync(AuthApiFactory factory, string email, string senha = "Wrong-Password-123", string? ip = null)
    {
        var browser = NewBrowser(factory, ip);
        return await browser.LoginAsync(email, senha);
    }

    private Task<(int Count, DateTimeOffset? LockedUntil)?> LockoutRowAsync(string hmacKey, string email) =>
        RowAsync(AuthHarness.Hmac(hmacKey, email.Trim().ToLowerInvariant()));

    /// <summary>Linha do PAR (identificador + IP), com a mesma função de produção.</summary>
    private Task<(int Count, DateTimeOffset? LockedUntil)?> PairRowAsync(string hmacKey, string email, string ip) =>
        RowAsync(IdentifierHasher.FromBase64(hmacKey).HashPair(email.Trim().ToLowerInvariant(), ip));

    private async Task<(int Count, DateTimeOffset? LockedUntil)?> RowAsync(byte[] hash)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT failed_count, locked_until FROM auth_lockout WHERE identifier_hash = @h");
        command.Parameters.AddWithValue("h", hash);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? (reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1)) : null;
    }

    [Fact]
    public async Task Credencial_errada_usuario_inexistente_conta_bloqueada_e_email_nao_confirmado_respondem_identico()
    {
        await using var factory = new AuthApiFactory(db);
        var existing = AuthHarness.NewEmail();
        var locked = AuthHarness.NewEmail();
        var unconfirmed = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, existing);
        await AuthHarness.CreateUserAsync(factory, locked);
        await AuthHarness.CreateUserAsync(factory, unconfirmed);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET email_confirmed = false WHERE email_normalized = @e", ("e", unconfirmed));
        var lockIp = AuthHarness.NewIp();
        for (var i = 0; i < 5; i++)
        {
            await FailAsync(factory, locked, ip: lockIp); // 5 falhas do MESMO IP bloqueiam o par
        }

        var senhaErrada = await FailAsync(factory, existing);
        var nonexistent = await FailAsync(factory, AuthHarness.NewEmail());
        var lockedCorrect = await FailAsync(factory, locked, AuthHarness.Senha, lockIp); // senha CERTA, mas o par está bloqueado
        var unconfirmedCorrect = await FailAsync(factory, unconfirmed, AuthHarness.Senha); // senha CERTA, e-mail não confirmado

        var fingerprints = new[] { senhaErrada, nonexistent, lockedCorrect, unconfirmedCorrect };
        Assert.All(fingerprints, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        var reference = await Http.FingerprintAsync(senhaErrada);
        foreach (var other in fingerprints.Skip(1))
        {
            Assert.Equal(reference, await Http.FingerprintAsync(other));
        }

        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(senhaErrada));
        Assert.DoesNotContain("bloque", await senhaErrada.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<long> AuthStatementCountAsync()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(
            "SELECT COALESCE(SUM(calls), 0)::bigint FROM pg_stat_statements WHERE userid = (SELECT oid FROM pg_roles WHERE rolname = 'catalog_auth')");
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Toda_recusa_de_login_executa_o_mesmo_numero_de_consultas_medido_no_servidor()
    {
        // T11/convenção do plano: critério estrutural = mesmo caminho e mesmo número de consultas (o tempo não é critério).
        await using var factory = new AuthApiFactory(db);
        var existing = AuthHarness.NewEmail();
        var locked = AuthHarness.NewEmail();
        var unconfirmed = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, existing);
        await AuthHarness.CreateUserAsync(factory, locked);
        await AuthHarness.CreateUserAsync(factory, unconfirmed);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET email_confirmed = false WHERE email_normalized = @e", ("e", unconfirmed));
        var lockIp = AuthHarness.NewIp();
        for (var i = 0; i < 5; i++)
        {
            await FailAsync(factory, locked, ip: lockIp);
        }

        await FailAsync(factory, existing); // aquece o anel do Data Protection e as conexões
        await DbWait.QuiesceAsync(db);

        var counts = new Dictionary<string, long>();
        foreach (var (name, email, senha) in new[]
        {
            ("senha errada", existing, "Wrong-Password-123"),
            ("inexistente", AuthHarness.NewEmail(), AuthHarness.Senha),
            ("bloqueada (senha certa)", locked, AuthHarness.Senha),
            ("e-mail não confirmado (senha certa)", unconfirmed, AuthHarness.Senha),
        })
        {
            var before = await AuthStatementCountAsync();
            Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(factory, email, senha, email == locked ? lockIp : null)).StatusCode);
            counts[name] = await AuthStatementCountAsync() - before;
        }

        Assert.True(counts.Values.Distinct().Count() == 1, "consultas por caminho: " + string.Join("; ", counts.Select(c => $"{c.Key}={c.Value}")));
        Assert.True(counts.Values.First() >= 5); // leitura do bloqueio, do usuário, escrita da contagem e o evento
    }

    [Fact]
    public async Task Cinco_falhas_do_mesmo_IP_bloqueiam_o_par_inclusive_email_inexistente_e_o_bloqueio_vale_entre_duas_instancias()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        await using var one = new AuthApiFactory(db, time);
        await using var two = new AuthApiFactory(db, time);
        var existing = AuthHarness.NewEmail();
        var ghost = AuthHarness.NewEmail(); // nunca criado
        await AuthHarness.CreateUserAsync(one, existing);
        var hmac = one.Options.HmacKey;
        var ip = AuthHarness.NewIp();

        foreach (var email in new[] { existing, ghost })
        {
            // 3 falhas na instância 1 e 2 na instância 2, do MESMO IP: a contagem está no banco, não na memória.
            for (var i = 0; i < 3; i++)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(one, email, ip: ip)).StatusCode);
            }

            for (var i = 0; i < 2; i++)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(two, email, ip: ip)).StatusCode);
            }

            var pair = await PairRowAsync(hmac, email, ip);
            Assert.Equal(5, pair!.Value.Count);
            Assert.NotNull(pair.Value.LockedUntil); // o PAR bloqueou...
            var identifier = await LockoutRowAsync(hmac, email);
            Assert.Equal(5, identifier!.Value.Count);
            Assert.Null(identifier.Value.LockedUntil); // ...a CONTA não (o limite por identificador é 20, de qualquer origem)
        }

        // auth_lockout é a ÚNICA contagem: os campos nativos do Identity ficam zerados (lockout nativo desligado).
        Assert.Equal(0, await AuthHarness.ScalarAsync<int>(db, "SELECT access_failed_count FROM app_user WHERE email_normalized = @e", ("e", existing)));
        Assert.Null(await AuthHarness.ScalarAsync<DateTimeOffset?>(db, "SELECT lockout_end FROM app_user WHERE email_normalized = @e", ("e", existing)));
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT lockout_enabled FROM app_user WHERE email_normalized = @e", ("e", existing)));
        var identity = one.Services.GetRequiredService<IOptions<IdentityOptions>>().Value.Lockout;
        Assert.False(identity.AllowedForNewUsers);
        Assert.Equal(int.MaxValue, identity.MaxFailedAccessAttempts);

        // Par bloqueado: nem a senha certa entra, em qualquer instância, com o mesmo corpo de sempre.
        Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(one, existing, AuthHarness.Senha, ip)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await FailAsync(two, existing, AuthHarness.Senha, ip)).StatusCode);
        Assert.Equal(5, (await PairRowAsync(hmac, existing, ip))!.Value.Count); // falha com bloqueio ativo não estende nem soma o par

        time.Advance(TimeSpan.FromSeconds(61)); // 1º degrau do backoff = 1 min
        var after = NewBrowser(two, ip);
        Assert.Equal(HttpStatusCode.OK, (await after.LoginAsync(existing)).StatusCode);
        Assert.Null(await PairRowAsync(hmac, existing, ip)); // login válido zera a contagem do PAR...
        Assert.Equal(5, (await LockoutRowAsync(hmac, existing))!.Value.Count); // ...mas NÃO a da conta (decai pela janela; ADR S5a A2)
    }

    [Fact]
    public async Task Falhas_fora_da_janela_de_15_minutos_nao_se_somam()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        for (var i = 0; i < 4; i++)
        {
            await FailAsync(factory, email);
        }

        factory.Time.Advance(TimeSpan.FromMinutes(16));
        await FailAsync(factory, email);

        Assert.Equal(1, (await LockoutRowAsync(factory.Options.HmacKey, email))!.Value.Count);
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Identificador_gravado_e_HMAC_com_a_chave_do_ambiente_e_nunca_hash_simples_nem_email()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await FailAsync(factory, "  " + email.ToUpperInvariant() + "  "); // normalizado: mesmo identificador

        var row = await LockoutRowAsync(factory.Options.HmacKey, email);
        Assert.Equal(1, row!.Value.Count);

        // Hash simples (sem segredo) e chave de outro ambiente NÃO acham a linha: o dicionário de e-mails não resolve.
        var plain = SHA256.HashData(Encoding.UTF8.GetBytes(email));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_lockout WHERE identifier_hash = @h", ("h", plain)));
        Assert.Null(await LockoutRowAsync(AuthKeys.Shared.Hmac == factory.Options.HmacKey ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : AuthKeys.Shared.Hmac, email));

        var kind = await AuthHarness.ScalarAsync<string>(db, "SELECT kind FROM auth_event WHERE identifier_hash = @h ORDER BY at_utc DESC LIMIT 1", ("h", AuthHarness.Hmac(factory.Options.HmacKey, email)));
        Assert.Equal("login_failed", kind);
        // auth_event não tem coluna de e-mail nem de senha.
        var columns = await AuthHarness.ScalarAsync<string>(db, "SELECT string_agg(column_name, ',') FROM information_schema.columns WHERE table_name = 'auth_event'");
        Assert.DoesNotContain("email", columns!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", columns!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_valido_grava_auth_event_e_a_11a_tentativa_por_minuto_do_mesmo_IP_recebe_429_com_Retry_After()
    {
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory, AuthHarness.NewIp());
        await browser.FetchCsrfAsync();

        for (var i = 0; i < 10; i++)
        {
            var response = await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var limited = await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123");

        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.Equal("AUTH_RATE_LIMITED", await Browser.ErrorCodeAsync(limited));
        var retry = int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(retry, 1, 60);

        // Outro IP não é afetado; e a próxima janela volta ao normal.
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory).LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123")).StatusCode);
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123")).StatusCode);
    }

    [Theory]
    [InlineData("\uFFFE")]
    [InlineData("\uFFFF")]
    [InlineData("\uFDD0")]
    [InlineData("a\uFFFEb")]
    public async Task Entrada_com_nao_caractere_Unicode_vira_credencial_invalida_no_mesmo_caminho_e_conta_no_lockout(string escaped)
    {
        // U+FFFE/U+FFFF/não-caracteres fazem string.Normalize lançar: antes viravam 500. Agora: o mesmo 401 de qualquer credencial errada.
        await using var factory = new AuthApiFactory(db);
        var real = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, real);
        var reference = await FailAsync(factory, real);
        var referencePrint = await Http.FingerprintAsync(reference);
        var invalid = System.Text.Json.JsonSerializer.Deserialize<string>("\"" + escaped + "\"")!;

        foreach (var (email, senha) in new[] { (real, invalid), (invalid + "@example.test", "Wrong-Password-123"), (invalid, invalid) })
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new LoginBody(email, senha), new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default });
            var browser = NewBrowser(factory);
            await browser.FetchCsrfAsync();
            var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", tweak: r =>
                r.Content = new StringContent(json, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(referencePrint, await Http.FingerprintAsync(response));
            Assert.Equal(1, (await LockoutRowAsync(factory.Options.HmacKey, email.Trim().ToLowerInvariant()))!.Value.Count >= 1 ? 1 : 0);
            Assert.DoesNotContain(invalid, factory.Logs.Output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Surrogate_solto_no_JSON_nunca_vira_500()
    {
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory);
        await browser.FetchCsrfAsync();

        var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/login", tweak: r =>
            r.Content = new StringContent("{\"email\":\"a\ud800@example.test\",\"password\":\"x\udc00y\"}", Encoding.UTF8, "application/json"));

        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest, response.StatusCode.ToString());
        Assert.DoesNotContain("INTERNAL_ERROR", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rate_limit_do_login_grava_uma_trilha_por_origem_por_minuto_sem_dado_pessoal()
    {
        await using var factory = new AuthApiFactory(db);
        var ip = AuthHarness.NewIp();
        var browser = NewBrowser(factory, ip);
        await browser.FetchCsrfAsync();
        for (var i = 0; i < 10; i++)
        {
            await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123");
        }

        for (var i = 0; i < 6; i++)
        {
            Assert.Equal((HttpStatusCode)429, (await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123")).StatusCode);
        }

        // 6 respostas 429, UMA linha (sem amplificar a escrita) e sem e-mail nem identificador.
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind = 'login_rate_limited' AND ip = @ip AND identifier_hash IS NULL AND user_id IS NULL", ("ip", ip)));
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        for (var i = 0; i < 11; i++)
        {
            await browser.LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123");
        }

        Assert.Equal(2L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind = 'login_rate_limited' AND ip = @ip", ("ip", ip))); // a nova janela grava a sua
    }

    [Fact]
    public async Task Login_bem_sucedido_registra_auth_event_sem_dado_pessoal()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email);

        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email)).StatusCode);

        var count = await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind = 'login_succeeded' AND user_id = @u AND identifier_hash = @h", ("u", id), ("h", AuthHarness.Hmac(factory.Options.HmacKey, email)));
        Assert.Equal(1L, count);
    }

    [Fact]
    public async Task Logs_nao_contem_senha_email_cookie_nem_token_em_login_valido_e_invalido()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        const string sentinela = "SENTINEL-Pass-Word-98765";
        await AuthHarness.CreateUserAsync(factory, email, sentinela);
        var browser = NewBrowser(factory);

        await browser.LoginAsync(email, sentinela + "x");
        var ok = await browser.LoginAsync(email, sentinela);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var token = browser.CsrfToken!;
        var cookie = browser.Cookies["__Host-cat.sid"];
        await browser.SessionAsync();

        var output = factory.Logs.Output;
        Assert.DoesNotContain("SENTINEL-Pass", output, StringComparison.Ordinal);
        Assert.DoesNotContain(email, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, output, StringComparison.Ordinal);
        Assert.DoesNotContain(cookie, output, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(AuthHarness.Hmac(factory.Options.HmacKey, email)), output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Auth_conecta_como_catalog_auth_que_nao_enxerga_tabela_de_tenant()
    {
        await using var auth = db.Source("catalog_auth", Route.Direct);
        foreach (var table in new[] { "tenant", "tenant_membership", "tenant_domain", "audit_log", "service_client" })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var command = auth.CreateCommand($"SELECT 1 FROM {table} LIMIT 1");
                await command.ExecuteScalarAsync();
            });
            Assert.Equal("42501", ex.SqlState); // insufficient_privilege
        }

        await using var ok = auth.CreateCommand("SELECT count(*) FROM auth_lockout");
        Assert.NotNull(await ok.ExecuteScalarAsync());
    }
}
