using System.Net;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>Mede o máximo de verificações de senha simultâneas (para provar o semáforo global do PBKDF2).</summary>
public sealed class ConcurrencySpy
{
    private int _current;
    private int _peak;

    public int Peak => Volatile.Read(ref _peak);

    public void Enter()
    {
        var now = Interlocked.Increment(ref _current);
        int seen;
        while ((seen = Volatile.Read(ref _peak)) < now && Interlocked.CompareExchange(ref _peak, now, seen) != seen)
        {
        }
    }

    public void Exit() => Interlocked.Decrement(ref _current);
}

public sealed class SpyingHasher(IPasswordHasher<AppUser> inner, ConcurrencySpy spy) : IPasswordHasher<AppUser>
{
    public string HashPassword(AppUser user, string password) => inner.HashPassword(user, password);

    public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        spy.Enter();
        try
        {
            return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
        finally
        {
            spy.Exit();
        }
    }
}

/// <summary>
/// S5a: mitigação do DoS direcionado por lockout (ADR S3 item 20) sem abrir brute force distribuído: par (identificador + IP) com 5 falhas,
/// identificador com 20 de qualquer origem, backoff 1/5/15 min, aviso ao titular; e o semáforo global do PBKDF2.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class LockoutBackoffTests(DatabaseFixture db)
{
    private static Task<HttpResponseMessage> LoginAsync(AuthApiFactory factory, string email, string ip, string senha) =>
        NewBrowser(factory, ip).LoginAsync(email, senha);

    private static async Task FailTimesAsync(AuthApiFactory factory, string email, string ip, int times)
    {
        for (var i = 0; i < times; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(factory, email, ip, "Wrong-Password-123")).StatusCode);
        }
    }

    private async Task<DateTimeOffset?> LockedUntilAsync(byte[] hash)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT locked_until FROM auth_lockout WHERE identifier_hash = @h");
        command.Parameters.AddWithValue("h", hash);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() && !reader.IsDBNull(0) ? reader.GetFieldValue<DateTimeOffset>(0) : null;
    }

    private static IdentifierHasher Hasher(AuthApiFactory factory) => IdentifierHasher.FromBase64(factory.Options.HmacKey);

    [Fact]
    public async Task Atacante_bloqueia_so_o_proprio_par_e_a_vitima_com_a_senha_certa_de_outro_IP_nao_e_bloqueada()
    {
        await using var factory = new AuthApiFactory(db);
        var victim = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, victim);
        var attacker = AuthHarness.NewIp();
        var home = AuthHarness.NewIp();

        await FailTimesAsync(factory, victim, attacker, 5); // o atacante conhece o e-mail e erra 5 vezes

        // O atacante está barrado (até com a senha certa, com a mesma resposta de sempre); a conta NÃO está bloqueada.
        var barred = await LoginAsync(factory, victim, attacker, AuthHarness.Senha);
        Assert.Equal(HttpStatusCode.Unauthorized, barred.StatusCode);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(barred));
        Assert.Null(await LockedUntilAsync(IdentifierHasher.FromBase64(factory.Options.HmacKey).Hash(victim)));
        Assert.NotNull(await LockedUntilAsync(Hasher(factory).HashPair(victim, attacker)));

        // A vítima, de outro IP, com a senha certa: entra.
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(factory, victim, home, AuthHarness.Senha)).StatusCode);
    }

    [Fact]
    public async Task Brute_force_distribuido_tem_teto_de_20_falhas_por_conta_e_derruba_a_conta_so_com_4_ou_mais_IPs()
    {
        await using var factory = new AuthApiFactory(db);
        var safe = AuthHarness.NewEmail();
        var hit = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, safe);
        await AuthHarness.CreateUserAsync(factory, hit);

        for (var i = 0; i < 3; i++) // 3 IPs x 5 = 15 falhas: ainda abaixo do teto da conta
        {
            await FailTimesAsync(factory, safe, AuthHarness.NewIp(), 5);
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(factory, safe, AuthHarness.NewIp(), AuthHarness.Senha)).StatusCode);

        for (var i = 0; i < 4; i++) // 4 IPs x 5 = 20: a conta inteira bloqueia (risco residual aceito e documentado: precisa de >= 4 IPs)
        {
            await FailTimesAsync(factory, hit, AuthHarness.NewIp(), 5);
        }

        var identifier = Hasher(factory).Hash(hit);
        Assert.NotNull(await LockedUntilAsync(identifier));
        var victim = await LoginAsync(factory, hit, AuthHarness.NewIp(), AuthHarness.Senha);
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(victim));

        factory.Time.Advance(TimeSpan.FromSeconds(61)); // 1º degrau do backoff: 1 min
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(factory, hit, AuthHarness.NewIp(), AuthHarness.Senha)).StatusCode);
    }

    [Fact]
    public async Task Backoff_cresce_1_5_15_15_minutos_e_volta_ao_primeiro_degrau_depois_de_uma_hora_calma()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var ip = AuthHarness.NewIp();
        var pair = Hasher(factory).HashPair(email, ip);
        var expected = new[] { 1, 5, 15, 15 };

        foreach (var minutes in expected)
        {
            await FailTimesAsync(factory, email, ip, 5);
            var lockedUntil = (await LockedUntilAsync(pair))!.Value;
            Assert.Equal(TimeSpan.FromMinutes(minutes), lockedUntil - factory.Time.GetUtcNow());

            factory.Time.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(factory, email, ip, AuthHarness.Senha)).StatusCode); // 1 s antes do fim: ainda barrado
            factory.Time.Advance(TimeSpan.FromSeconds(2));                                                                    // o bloqueio acabou; a pessoa erra de novo
        }

        // Uma hora sem novo bloqueio: o degrau volta ao primeiro (1 min), não ao teto de 15.
        factory.Time.Advance(TimeSpan.FromHours(1));
        await FailTimesAsync(factory, email, ip, 5);
        Assert.Equal(TimeSpan.FromMinutes(1), (await LockedUntilAsync(pair))!.Value - factory.Time.GetUtcNow());
    }

    [Fact]
    public async Task Bloqueio_avisa_o_titular_por_email_uma_vez_por_hora_e_nao_avisa_conta_inexistente()
    {
        await using var factory = new AuthApiFactory(db);
        var victim = AuthHarness.NewEmail();
        var ghost = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, victim);
        var ip = AuthHarness.NewIp();

        await FailTimesAsync(factory, victim, ip, 5);
        await FailTimesAsync(factory, ghost, ip, 5);
        var first = await MailAsync(factory, EmailKind.AccountLocked, victim);
        Assert.Single(first);
        Assert.Equal(victim, first[0].To);
        Assert.Empty(first[0].Data); // o aviso não carrega segredo nem link
        Assert.Empty(await MailAsync(factory, EmailKind.AccountLocked, ghost)); // inexistente: nada, e a resposta HTTP foi a mesma

        factory.Time.Advance(TimeSpan.FromMinutes(2)); // fim do 1º degrau; novo bloqueio dentro da MESMA hora
        await FailTimesAsync(factory, victim, ip, 5);
        Assert.Single(await MailAsync(factory, EmailKind.AccountLocked, victim)); // sem spam contra o titular

        factory.Time.Advance(TimeSpan.FromHours(2));
        await FailTimesAsync(factory, victim, ip, 5);
        Assert.Equal(2, (await MailAsync(factory, EmailKind.AccountLocked, victim)).Count);
    }

    [Fact]
    public async Task Semaforo_global_do_PBKDF2_limita_a_concorrencia_e_nao_deixa_vaga_vazar()
    {
        var spy = new ConcurrencySpy();
        await using var factory = new AuthApiFactory(db, options: new AuthApiOptions
        {
            Extra = new Dictionary<string, string> { ["Auth:Hashing:MaxConcurrency"] = "2", ["Auth:Hashing:QueueTimeout"] = "00:01:00" },
            Services = services => services.Replace(ServiceDescriptor.Scoped<IPasswordHasher<AppUser>>(sp =>
                new SpyingHasher(new NormalizingPasswordHasher(sp.GetRequiredService<IOptions<AuthOptions>>()), spy))),
        });
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        await LoginAsync(factory, email, AuthHarness.NewIp(), "Wrong-Password-123"); // aquece o anel do Data Protection

        // 16 logins simultâneos (IPs distintos: o limite por IP não interfere). Sem o semáforo o pico seria o número de threads do pool.
        var responses = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => LoginAsync(factory, email, AuthHarness.NewIp(), "Wrong-Password-123"))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        Assert.InRange(spy.Peak, 1, 2);
        Assert.Equal(2, factory.Services.GetRequiredService<PasswordHashGate>().Available); // todas as vagas devolvidas
    }

    [Fact]
    public async Task Sem_vaga_no_semaforo_a_recusa_e_503_fail_closed_sem_contar_falha_e_cobre_login_reauth_e_reset()
    {
        await using var factory = new AuthApiFactory(db, options: new AuthApiOptions
        {
            Extra = new Dictionary<string, string> { ["Auth:Hashing:MaxConcurrency"] = "1", ["Auth:Hashing:QueueTimeout"] = "00:00:00.100" },
        });
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email);
        var session = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await session.LoginAsync(email)).StatusCode);
        var gate = factory.Services.GetRequiredService<PasswordHashGate>();
        var ip = AuthHarness.NewIp();

        using (var held = await gate.TryEnterAsync(CancellationToken.None))
        {
            Assert.NotNull(held); // a única vaga está ocupada
            var login = await LoginAsync(factory, email, ip, AuthHarness.Senha);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, login.StatusCode);
            Assert.Equal("SERVICE_UNAVAILABLE", await Browser.ErrorCodeAsync(login));
            Assert.Equal("5", login.Headers.GetValues("Retry-After").Single());
            var otherAttempt = await LoginAsync(factory, email, ip, "Wrong-Password-123"); // mesma recusa para qualquer senha: sem oráculo
            Assert.Equal(await Http.FingerprintAsync(login), await Http.FingerprintAsync(otherAttempt));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await session.ReauthAsync()).StatusCode);
            var reset = NewBrowser(factory);
            await reset.FetchCsrfAsync();
            var token = await TokenFor(factory, id);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await reset.SendAsync(HttpMethod.Post, "/api/v1/password/reset/confirm", new ResetConfirmBody(id, token, "Brand-New-Horse-Staple-77"))).StatusCode);
        }

        // A recusa por falta de vaga NÃO contou falha de senha (um flood de logins não bloqueia a conta de ninguém): nenhuma linha nova em
        // auth_lockout, nem para a conta nem para o par (o login anterior com sucesso as apagou), e nenhum failed_count.
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_lockout WHERE identifier_hash = ANY(@h)", ("h", new[] { Hasher(factory).Hash(email), Hasher(factory).HashPair(email, ip) })));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT COALESCE(sum(failed_count), 0) FROM auth_lockout WHERE identifier_hash = ANY(@h)", ("h", new[] { Hasher(factory).Hash(email), Hasher(factory).HashPair(email, ip) })));
        Assert.Null(await LockedUntilAsync(Hasher(factory).HashPair(email, ip)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind IN ('login_failed','login_blocked') AND identifier_hash = @h", ("h", Hasher(factory).Hash(email))));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(factory, email, ip, AuthHarness.Senha)).StatusCode); // liberada a vaga, volta ao normal
    }

    private static async Task<string> TokenFor(AuthApiFactory factory, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(userId.ToString()))!);
    }
}
