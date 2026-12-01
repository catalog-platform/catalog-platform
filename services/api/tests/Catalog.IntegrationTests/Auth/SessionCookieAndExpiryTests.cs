using System.Buffers.Binary;
using System.Net;
using Catalog.Application.Auth;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S3: cookies (T17), expiração ociosa/absoluta, revogação por SecurityStamp, hash e rehash.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SessionCookieAndExpiryTests(DatabaseFixture db)
{
    private static readonly WebApplicationFactoryClientOptions NoCookies = new() { HandleCookies = false, AllowAutoRedirect = false };

    private static Browser NewBrowser(AuthApiFactory factory) => new(factory.CreateClient(NoCookies));

    private static void AssertHostOnlyCookie(string raw, string name)
    {
        Assert.StartsWith(name + "=", raw, StringComparison.Ordinal);
        Assert.StartsWith("__Host-", raw, StringComparison.Ordinal);
        var attributes = raw.Split(';').Select(a => a.Trim().ToLowerInvariant()).ToArray();
        Assert.Contains("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain(attributes, a => a.StartsWith("domain", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Set_Cookie_cru_do_login_tem_prefixo_Host_Secure_HttpOnly_Strict_sem_Domain_e_sem_validade()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);

        var response = await browser.LoginAsync(email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = Assert.Single(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        AssertHostOnlyCookie(raw, "__Host-cat.sid");
        // Cookie de sessão do navegador: sem Max-Age nem Expires (ADR: sem "lembrar de mim").
        Assert.DoesNotContain("max-age", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cookie_do_CSRF_tem_os_mesmos_atributos()
    {
        await using var factory = new AuthApiFactory(db);
        var browser = NewBrowser(factory);

        await browser.FetchCsrfAsync();

        AssertHostOnlyCookie(Assert.Single(browser.LastSetCookies, c => c.StartsWith("__Host-cat.csrf=", StringComparison.Ordinal)), "__Host-cat.csrf");
    }

    [Fact]
    public async Task Cookie_do_segundo_fator_tem_os_mesmos_atributos_e_validade_de_5_minutos()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET two_factor_enabled = true WHERE email_normalized = @e", ("e", email));
        var browser = NewBrowser(factory);

        var response = await browser.LoginAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(response));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        var raw = Assert.Single(browser.LastSetCookies, c => c.StartsWith("__Host-cat.2fa=", StringComparison.Ordinal));
        AssertHostOnlyCookie(raw, "__Host-cat.2fa");
        Assert.Contains("max-age=300", raw, StringComparison.OrdinalIgnoreCase);

        // O ticket vale 5 min (relógio falso): aos 4 min 59 s ainda lê; passados 5 min, não.
        factory.Time.Advance(TimeSpan.FromSeconds(299));
        Assert.True((bool)(await Browser.Json(await browser.SendAsync(HttpMethod.Get, "/__test/2fa")))["succeeded"]!);
        factory.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.False((bool)(await Browser.Json(await browser.SendAsync(HttpMethod.Get, "/__test/2fa")))["succeeded"]!);
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync()); // o 2º fator pendente não é sessão
    }

    [Fact]
    public async Task Sessao_ociosa_por_2_horas_expira_e_atividade_renova()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);

        factory.Time.Advance(TimeSpan.FromMinutes(119));
        Assert.Equal(HttpStatusCode.OK, await browser.SessionStatusAsync()); // atividade antes de 2 h: ticket renovado
        factory.Time.Advance(TimeSpan.FromMinutes(119));
        Assert.Equal(HttpStatusCode.OK, await browser.SessionStatusAsync()); // 238 min no total, mas só 119 ociosos

        factory.Time.Advance(TimeSpan.FromMinutes(121)); // ociosidade > 2 h
        var response = await browser.SessionAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Treze_horas_de_atividade_continua_com_ticket_renovado_caem_com_AUTH_SESSION_EXPIRED()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);

        var renewals = 0;
        HttpResponseMessage? last = null;
        for (var minutes = 30; minutes <= 13 * 60; minutes += 30)
        {
            factory.Time.Advance(TimeSpan.FromMinutes(30));
            last = await browser.SessionAsync();
            if (minutes < 12 * 60)
            {
                Assert.Equal(HttpStatusCode.OK, last.StatusCode);
                renewals += browser.LastSetCookies.Count(c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal) && !c.Contains("1970", StringComparison.Ordinal));
            }
            else
            {
                // 12 h exatos em diante: o claim imutável auth_start_utc vence, mesmo com IssuedUtc sempre renovado.
                Assert.Equal(HttpStatusCode.Unauthorized, last.StatusCode);
                Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(last));
            }
        }

        Assert.True(renewals >= 20, $"o ticket deveria ter sido reemitido a cada validação (renovações vistas: {renewals})");
        Assert.Equal(HttpStatusCode.Unauthorized, last!.StatusCode); // 13 h
    }

    [Fact]
    public async Task Operador_cai_com_4_horas_e_1_minuto_e_usuario_comum_nao()
    {
        await using var factory = new AuthApiFactory(db);
        var operatorEmail = AuthHarness.NewEmail();
        var userEmail = AuthHarness.NewEmail();
        var operatorId = await AuthHarness.CreateUserAsync(factory, operatorEmail, isOperator: true);
        await AuthHarness.CreateUserAsync(factory, userEmail);
        var op = NewBrowser(factory);
        var user = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await op.SendAsync(HttpMethod.Get, $"/__test/operator-session/{operatorId}", withCsrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.LoginAsync(userEmail)).StatusCode);
        Assert.True((bool)(await Browser.Json(await op.SessionAsync()))["isOperator"]!);

        for (var minutes = 10; minutes <= 251; minutes += 10)
        {
            factory.Time.Advance(TimeSpan.FromMinutes(10)); // ociosidade do operador é 15 min: atividade a cada 10
            var operatorStatus = await op.SessionStatusAsync();
            Assert.Equal(minutes < 240 ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, operatorStatus);
            Assert.Equal(HttpStatusCode.OK, await user.SessionStatusAsync()); // controle: 12 h
        }

        var expired = await op.SessionAsync();
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(expired)); // 4 h 10 min, bem além de 4 h 1 min
    }

    [Fact]
    public async Task Operador_ocioso_por_15_minutos_expira()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email, isOperator: true);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, $"/__test/operator-session/{id}", withCsrf: false)).StatusCode);

        factory.Time.Advance(TimeSpan.FromMinutes(16));

        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());
    }

    [Fact]
    public async Task Sair_de_todos_rotaciona_o_stamp_e_o_ticket_antigo_cai_em_ate_2_minutos()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var first = NewBrowser(factory);
        var second = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await first.LoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.LoginAsync(email)).StatusCode);

        var rotated = await second.SendAsync(HttpMethod.Post, "/api/v1/session/logout-all");
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var stopwatch = factory.Time.GetUtcNow();

        // Dentro do intervalo do validador (1 min) o ticket antigo ainda é aceito: é a janela documentada (ADR B3).
        factory.Time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(HttpStatusCode.OK, await first.SessionStatusAsync());

        factory.Time.Advance(TimeSpan.FromSeconds(41)); // 61 s: o validador revalida o stamp
        var response = await first.SessionAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(response));
        Assert.True(factory.Time.GetUtcNow() - stopwatch <= TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, await second.SessionStatusAsync()); // quem pediu também sai
    }

    [Fact]
    public async Task Troca_de_senha_rotaciona_o_stamp_e_o_ticket_antigo_cai_em_ate_2_minutos()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);

        const string novaSenha = "Another-Strong-Pass-77";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            Assert.True((await users.ChangePasswordAsync(user, AuthHarness.Senha, novaSenha)).Succeeded);
        }

        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());

        var fresh = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.LoginAsync(email, AuthHarness.Senha)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fresh.LoginAsync(email, novaSenha)).StatusCode);
    }

    [Fact]
    public async Task Logout_apaga_o_cookie_mas_ticket_copiado_segue_valido_ate_o_stamp_mudar_limitacao_B3()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);
        var thief = browser.CloneWithCookies(factory.CreateClient(NoCookies)); // ticket copiado antes do logout

        var logout = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/logout");

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        var deletion = Assert.Single(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        Assert.StartsWith("__Host-cat.sid=;", deletion, StringComparison.Ordinal);
        Assert.Contains("expires=Thu, 01 Jan 1970", deletion, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("__Host-cat.sid", browser.Cookies.Keys);
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());

        // LIMITAÇÃO ACEITA (ADR-0003 B3 [A], risco T-3/C-1): o stamp é por usuário; o logout não invalida o ticket copiado.
        factory.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.OK, await thief.SessionStatusAsync());

        // Só "sair de todos" (ou troca de senha) o derruba.
        var other = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await other.LoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.SendAsync(HttpMethod.Post, "/api/v1/session/logout-all")).StatusCode);
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Unauthorized, await thief.SessionStatusAsync());
    }

    [Fact]
    public async Task Hash_de_100000_iteracoes_e_regravado_com_220000_no_login()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var legacy = new PasswordHasher<AppUser>(Options.Create(new PasswordHasherOptions { IterationCount = 100_000 })).HashPassword(new AppUser(), AuthHarness.Senha);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET password_hash = @h WHERE email_normalized = @e", ("h", legacy), ("e", email));
        Assert.Equal(100_000, Iterations(legacy));

        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);

        var after = await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE email_normalized = @e", ("e", email));
        Assert.Equal(220_000, Iterations(after!));
        var again = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await again.LoginAsync(email)).StatusCode); // o hash novo continua verificando a mesma senha
    }

    [Fact]
    public async Task Usuario_novo_nasce_com_hash_de_220000_iteracoes_e_confirmado()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        var hash = await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE email_normalized = @e", ("e", email));
        Assert.Equal(220_000, Iterations(hash!));
        Assert.Equal(220_000, factory.Services.GetRequiredService<IOptions<AuthOptions>>().Value.PasswordIterations);
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT email_confirmed FROM app_user WHERE email_normalized = @e", ("e", email)));
    }

    [Fact]
    public async Task Operador_sem_MFA_nao_recebe_sessao_nem_cookie_intermediario()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email, isOperator: true); // sem two_factor_enabled
        var browser = NewBrowser(factory);

        var response = await browser.LoginAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(response));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.2fa=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());
    }

    [Fact]
    public async Task Operador_com_2FA_so_recebe_o_cookie_intermediario_ate_a_verificacao()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email, isOperator: true);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET two_factor_enabled = true WHERE email_normalized = @e", ("e", email));
        var browser = NewBrowser(factory);

        var response = await browser.LoginAsync(email);

        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(response));
        Assert.Contains(browser.LastSetCookies, c => c.StartsWith("__Host-cat.2fa=", StringComparison.Ordinal));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());
    }

    [Fact]
    public async Task Ticket_de_operador_sem_mfa_at_utc_e_recusado_e_emitir_sessao_de_operador_sem_MFA_lanca()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email, isOperator: true);
        var browser = NewBrowser(factory);

        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, $"/__test/operator-session-nomfa/{id}", withCsrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.SessionStatusAsync());

        await using var scope = factory.Services.CreateAsyncScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByIdAsync(id.ToString()))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<SessionService>().SignInAsync(new Microsoft.AspNetCore.Http.DefaultHttpContext(), user, null));
    }

    internal static int Iterations(string hash)
    {
        var bytes = Convert.FromBase64String(hash);
        Assert.Equal(0x01, bytes[0]); // Identity V3
        return (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(5, 4));
    }
}
