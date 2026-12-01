using System.Net;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Domain.Authentication;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>
/// Instância para as rajadas (dezenas de clientes HTTP em voo): o <c>WebApplicationFactory.DisposeAsync</c> do framework lança
/// <see cref="NullReferenceException"/> de forma intermitente ao encerrar depois de rajadas (defeito do harness, depois de todas as asserções).
/// </summary>
public sealed class BurstFactory(DatabaseFixture db, AuthApiOptions? options = null) : AuthApiFactory(db, null, options)
{
    public BurstFactory(DatabaseFixture db, Microsoft.Extensions.Time.Testing.FakeTimeProvider time) : this(db)
    {
        Time.SetUtcNow(time.GetUtcNow());
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        catch (NullReferenceException)
        {
            // encerramento do host de teste; nada do produto
        }
    }
}

/// <summary>
/// Revisão da S5a: rajadas PARALELAS não passam dos limites. A tentativa é reservada (contada) no banco ANTES de ser avaliada, então o número
/// de avaliações que chegam a ser feitas é exatamente o limite, e o resto é recusado como bloqueado. Também: um código TOTP, um código de
/// recuperação e um token de reset valem uma única vez mesmo com pedidos simultâneos.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ConcurrencyTests(DatabaseFixture db)
{
    private const int Burst = 60;

    private static BurstFactory Wide(DatabaseFixture db, int twoFactorMaxFailures = 5) => new(db, new AuthApiOptions
    {
        // O limite por IP é outro controle (testado à parte): aqui é afastado para a rajada medir só o lockout.
        Extra = new Dictionary<string, string>
        {
            ["Auth:Login:PerOriginPerMinute"] = "10000",
            ["Auth:TwoFactor:PerOriginPerMinute"] = "10000",
            ["Auth:Hashing:QueueTimeout"] = "00:02:00", // a rajada mede o lockout, não o semáforo (testado à parte)
            ["Auth:TwoFactor:MaxFailures"] = twoFactorMaxFailures.ToString(System.Globalization.CultureInfo.InvariantCulture),
        },
    });

    private async Task<long> EventsAsync(string kind, byte[]? identifier = null, Guid? user = null) =>
        await AuthHarness.ScalarAsync<long>(
            db,
            "SELECT count(*) FROM auth_event WHERE kind = @k AND (@h::bytea IS NULL OR identifier_hash = @h::bytea) AND (@u::uuid IS NULL OR user_id = @u::uuid)",
            ("k", kind), ("h", identifier), ("u", user));

    private static async Task<HttpStatusCode[]> BurstAsync(IEnumerable<Func<Task<HttpResponseMessage>>> calls) =>
        [.. (await Task.WhenAll(calls.Select(c => Task.Run(async () => (await c()).StatusCode)))).ToArray()];

    [Fact]
    public async Task Rajada_de_60_senhas_erradas_do_mesmo_IP_avalia_exatamente_5_e_o_resto_e_bloqueio()
    {
        await using var factory = Wide(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var ip = AuthHarness.NewIp();
        var identifier = IdentifierHasher.FromBase64(factory.Options.HmacKey).Hash(email);

        var statuses = await BurstAsync(Enumerable.Range(0, Burst).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => NewBrowser(factory, ip).LoginAsync(email, "Wrong-Password-123")));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(5, await EventsAsync("login_failed", identifier));         // só 5 tentativas foram AVALIADAS (limite do par)...
        Assert.Equal(Burst - 5, await EventsAsync("login_blocked", identifier)); // ...as outras 55 já encontraram o par bloqueado
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory, ip).LoginAsync(email, AuthHarness.Senha)).StatusCode); // e o par segue bloqueado
    }

    [Fact]
    public async Task Rajada_de_60_senhas_erradas_de_IPs_distintos_avalia_exatamente_20_o_teto_da_conta()
    {
        await using var factory = Wide(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var identifier = IdentifierHasher.FromBase64(factory.Options.HmacKey).Hash(email);

        var statuses = await BurstAsync(Enumerable.Range(0, Burst).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => NewBrowser(factory).LoginAsync(email, "Wrong-Password-123")));

        Assert.True(statuses.All(s => s == HttpStatusCode.Unauthorized), string.Join(",", statuses.Distinct()) + factory.Logs.Output[Math.Max(0, factory.Logs.Output.IndexOf("exceptionType", StringComparison.Ordinal))..][..300]);
        Assert.Equal(20, await EventsAsync("login_failed", identifier));
        Assert.Equal(Burst - 20, await EventsAsync("login_blocked", identifier));
    }

    private static async Task<List<Browser>> TwoFactorClonesAsync(AuthApiFactory factory, string email, int count)
    {
        var first = NewBrowser(factory);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await first.LoginAsync(email)));
        return [.. Enumerable.Range(0, count).Select(_ => first.CloneWithCookies(factory.CreateClient(NoCookies)))];
    }

    private static Task<HttpResponseMessage> TwoFactorAsync(Browser browser, string code) =>
        browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody(code));

    [Fact]
    public async Task Rajada_de_60_codigos_TOTP_errados_avalia_exatamente_5_e_o_codigo_certo_depois_tambem_e_recusado()
    {
        await using var factory = Wide(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var clones = await TwoFactorClonesAsync(factory, enrolled.Email, Burst);
        var wrong = Enumerable.Range(-1, 3).Select(o => CodeNow(factory, enrolled.Secret, o)).Contains("000000") ? "000001" : "000000";

        var statuses = await BurstAsync(clones.Select<Browser, Func<Task<HttpResponseMessage>>>(b => () => TwoFactorAsync(b, wrong)));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(5, await EventsAsync("two_factor_failed", user: enrolled.UserId));
        var right = await TwoFactorAsync(clones[0], CodeNow(factory, enrolled.Secret));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(right)); // bloqueado de verdade
    }

    [Fact]
    public async Task Rajada_de_60_recovery_codes_errados_avalia_exatamente_5()
    {
        await using var factory = Wide(db);
        var enrolled = await EnrollAsync(factory);
        var clones = await TwoFactorClonesAsync(factory, enrolled.Email, Burst);

        var statuses = await BurstAsync(clones.Select<Browser, Func<Task<HttpResponseMessage>>>((b, i) => () => TwoFactorAsync(b, "AAAAA-AAAA" + "BCDEFGHJKLMNPQRSTUVWXYZ234567"[i % 29])));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(5, await EventsAsync("two_factor_failed", user: enrolled.UserId));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(await TwoFactorAsync(clones[0], enrolled.RecoveryCodes[0]))); // código certo, já bloqueado
    }

    [Fact]
    public async Task Oito_pedidos_simultaneos_com_o_mesmo_TOTP_dao_exatamente_um_sucesso()
    {
        await using var factory = Wide(db, twoFactorMaxFailures: 100);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var clones = await TwoFactorClonesAsync(factory, enrolled.Email, 8);
        var code = CodeNow(factory, enrolled.Secret);

        var statuses = await BurstAsync(clones.Select<Browser, Func<Task<HttpResponseMessage>>>(b => () => TwoFactorAsync(b, code)));

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(7, statuses.Count(s => s == HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task Oito_pedidos_simultaneos_com_o_mesmo_recovery_code_dao_exatamente_um_sucesso()
    {
        await using var factory = Wide(db, twoFactorMaxFailures: 100);
        var enrolled = await EnrollAsync(factory);
        var clones = await TwoFactorClonesAsync(factory, enrolled.Email, 8);

        var statuses = await BurstAsync(clones.Select<Browser, Func<Task<HttpResponseMessage>>>(b => () => TwoFactorAsync(b, enrolled.RecoveryCodes[0])));

        Assert.True(statuses.Count(s => s == HttpStatusCode.OK) == 1 && statuses.Count(s => s == HttpStatusCode.Unauthorized) == 7, string.Join(",", statuses) + factory.Logs.Output[Math.Max(0, factory.Logs.Output.IndexOf("exceptionType", StringComparison.Ordinal))..][..400]);
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM mfa_recovery_code WHERE user_id = @u AND used_at IS NOT NULL", ("u", enrolled.UserId)));
    }

    [Fact]
    public async Task Armazem_avanca_o_passo_TOTP_e_consome_o_recovery_code_uma_so_vez_sob_16_chamadas_paralelas()
    {
        // No nível do armazém (sem o filtro prévio do Totp.Verify): a CONDIÇÃO DO UPDATE é o que impede o reuso entre instâncias.
        await using var factory = new BurstFactory(db);
        var enrolled = await EnrollAsync(factory);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        var hash = hasher.HashRecoveryCode(enrolled.UserId, RecoveryCodes.Normalize(enrolled.RecoveryCodes[0])!);
        var step = Totp.StepOf(factory.Time.GetUtcNow()) + 5;

        var advances = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IMfaStore>().TryAdvanceStepAsync(enrolled.UserId, step, CancellationToken.None);
        })));
        var consumes = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IMfaStore>().TryConsumeRecoveryAsync(enrolled.UserId, hash, CancellationToken.None);
        })));

        Assert.Equal(1, advances.Count(a => a));
        Assert.Equal(1, consumes.Count(c => c));
    }

    [Fact]
    public async Task Um_unico_IP_nao_bloqueia_a_conta_25_falhas_de_um_IP_e_a_vitima_de_outro_IP_entra()
    {
        await using var factory = new BurstFactory(db, new AuthApiOptions { Extra = new Dictionary<string, string> { ["Auth:Login:PerOriginPerMinute"] = "1000" } });
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        var attacker = AuthHarness.NewIp();

        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory, attacker).LoginAsync(email, "Wrong-Password-123")).StatusCode);
        }

        // O identificador só contou as 5 tentativas AVALIADAS do par; as 20 seguintes (par já bloqueado) não somaram na conta.
        var accountCount = await AuthHarness.ScalarAsync<int>(db, "SELECT failed_count FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email)));
        Assert.True(accountCount <= 5, "failed_count da conta = " + accountCount);
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT locked_until IS NOT NULL FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email))));

        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory, "198.51.100.9").LoginAsync(email, AuthHarness.Senha)).StatusCode);
    }

    [Fact]
    public async Task Login_valido_de_outro_IP_nao_apaga_o_contador_da_conta_durante_ataque_distribuido()
    {
        await using var factory = new BurstFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        for (var i = 0; i < 3; i++)
        {
            var ip = AuthHarness.NewIp();
            for (var j = 0; j < 5; j++)
            {
                await NewBrowser(factory, ip).LoginAsync(email, "Wrong-Password-123");
            }
        }

        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email, AuthHarness.Senha)).StatusCode); // 15 falhas distribuídas, o titular entra
        Assert.Equal(15, await AuthHarness.ScalarAsync<int>(db, "SELECT failed_count FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email)))); // e o orçamento do atacante NÃO foi zerado

        var last = AuthHarness.NewIp();
        for (var j = 0; j < 5; j++)
        {
            await NewBrowser(factory, last).LoginAsync(email, "Wrong-Password-123");
        }

        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT locked_until IS NOT NULL FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email)))); // 4 IPs x 5 ainda bloqueiam a conta
    }

    private static async Task FailFromAsync(AuthApiFactory factory, string email, int ips, int perIp)
    {
        for (var i = 0; i < ips; i++)
        {
            var ip = AuthHarness.NewIp();
            for (var j = 0; j < perIp; j++)
            {
                await NewBrowser(factory, ip).LoginAsync(email, "Wrong-Password-123");
            }
        }
    }

    [Fact]
    public async Task Login_valido_que_bate_o_limite_nao_bloqueia_a_conta_mesmo_com_relogio_de_100_ns()
    {
        // Relógio com ticks que o timestamptz (1 us) não representa: a versão com "reserva + devolução" nunca desfazia o bloqueio (B1).
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero).AddTicks(7));
        await using var factory = new BurstFactory(db, time);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        await FailFromAsync(factory, email, ips: 3, perIp: 5);
        await FailFromAsync(factory, email, ips: 1, perIp: 4); // conta em 19 de 20

        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email, AuthHarness.Senha)).StatusCode); // a 20ª tentativa é VÁLIDA
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email, AuthHarness.Senha)).StatusCode); // outro IP, também entra
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT locked_until IS NOT NULL FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email))));
        Assert.Equal(19, await AuthHarness.ScalarAsync<int>(db, "SELECT failed_count FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email)))); // válido não soma
    }

    [Fact]
    public async Task Trinta_logins_validos_simultaneos_com_a_conta_perto_do_limite_nao_a_bloqueiam()
    {
        await using var factory = Wide(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        await FailFromAsync(factory, email, ips: 2, perIp: 5);
        await FailFromAsync(factory, email, ips: 1, perIp: 3); // conta em 13 de 20

        var statuses = await BurstAsync(Enumerable.Range(0, 30).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => NewBrowser(factory).LoginAsync(email, AuthHarness.Senha)));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s));
        Assert.Equal(13, await AuthHarness.ScalarAsync<int>(db, "SELECT failed_count FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email))));
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT locked_until IS NOT NULL FROM auth_lockout WHERE identifier_hash = @h", ("h", hasher.Hash(email))));
    }

    [Fact]
    public async Task Clear_de_duas_chaves_concorrente_com_o_registro_nao_da_deadlock_nem_excecao()
    {
        await using var factory = new BurstFactory(db);
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        var email = AuthHarness.NewEmail();
        var keys = new[] { hasher.Hash(email), hasher.HashPair(email, "10.1.1.1") };
        var rule = LockoutRule.ForIdentifier(new AuthOptions.LockoutOptions());
        var before = await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()");

        using var limit = new SemaphoreSlim(6); // o PgBouncer do teste tem poucas conexões de servidor: paralelismo limitado, ainda concorrente
        await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(async () =>
        {
            await limit.WaitAsync();
            try
            {
            await using var scope = factory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<ILockoutStore>();
            if (i % 2 == 0)
            {
                await store.RegisterFailureAsync([(keys[0], rule, true), (keys[1], rule, false)], CancellationToken.None);
            }
            else
            {
                await store.ClearAsync([keys[1], keys[0]], CancellationToken.None); // ordem "errada" de propósito
            }
            }
            finally
            {
                limit.Release();
            }
        })));

        Assert.Equal(before, await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()"));
    }

    [Fact]
    public async Task Falhas_e_logins_validos_concorrentes_nao_geram_5xx_nem_deadlock()
    {
        await using var factory = Wide(db);
        var emails = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var email = AuthHarness.NewEmail();
            await AuthHarness.CreateUserAsync(factory, email);
            emails.Add(email);
        }

        var before = await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()");
        var calls = Enumerable.Range(0, 80).Select<int, Func<Task<HttpResponseMessage>>>(i => () =>
            NewBrowser(factory, "10.9." + (i % 4) + "." + (i % 7)).LoginAsync(emails[i % 4], i % 3 == 0 ? AuthHarness.Senha : "Wrong-Password-123"));
        var statuses = await BurstAsync(calls);

        Assert.All(statuses, s => Assert.True(s is HttpStatusCode.OK or HttpStatusCode.Unauthorized, s.ToString()));
        Assert.Equal(before, await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()"));
    }

    [Fact]
    public async Task Seis_confirmacoes_simultaneas_do_mesmo_token_de_reset_dao_um_204_e_o_resto_422()
    {
        await using var factory = new BurstFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var request = NewBrowser(factory);
        await request.FetchCsrfAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await request.SendAsync(HttpMethod.Post, "/api/v1/password/reset", new { email })).StatusCode);
        var (id, token, _) = ParseResetLink((await MailAsync(factory, EmailKind.PasswordResetLink, email))[^1].Data["link"]);

        var statuses = await BurstAsync(Enumerable.Range(0, 6).Select<int, Func<Task<HttpResponseMessage>>>(_ => async () =>
        {
            var browser = NewBrowser(factory);
            await browser.FetchCsrfAsync();
            return await browser.SendAsync(HttpMethod.Post, "/api/v1/password/reset/confirm", new ResetConfirmBody(id, token, "Brand-New-Horse-Staple-77"));
        }));

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.NoContent));
        Assert.Equal(5, statuses.Count(s => s == (HttpStatusCode)422));
    }

    [Fact]
    public async Task Cookie_intermediario_do_2o_fator_nao_sobrevive_a_troca_de_senha_entre_o_login_e_o_codigo()
    {
        await using var factory = new BurstFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var browser = NewBrowser(factory);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await browser.LoginAsync(enrolled.Email)));

        await using (var scope = factory.Services.CreateAsyncScope()) // a senha é redefinida (stamp rotaciona) enquanto o cookie intermediário está no navegador
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.True((await users.UpdateSecurityStampAsync((await users.FindByIdAsync(enrolled.UserId.ToString()))!)).Succeeded);
        }

        var response = await TwoFactorAsync(browser, CodeNow(factory, enrolled.Secret));
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(response));
        Assert.DoesNotContain(browser.Cookies.Keys, k => k == "__Host-cat.sid");
    }
}
