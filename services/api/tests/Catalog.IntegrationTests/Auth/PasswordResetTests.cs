using System.Net;
using Catalog.Application.Email;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>Enviador que BLOQUEIA até ser liberado: prova que a resposta do reset não espera o envio.</summary>
public sealed class BlockingEmailSender : IEmailSender
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _finished;

    public int Finished => Volatile.Read(ref _finished);

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Started.TrySetResult();
        await Release.Task.WaitAsync(cancellationToken);
        Interlocked.Increment(ref _finished);
    }
}

/// <summary>S5a: redefinição de senha (T11, B4): resposta igual, envio assíncrono, URL da configuração, token de 30 min e uso único.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PasswordResetTests(DatabaseFixture db)
{
    private const string NovaSenha = "Brand-New-Horse-Staple-77";

    private static async Task<HttpResponseMessage> RequestAsync(AuthApiFactory factory, string email, string? ip = null, Action<HttpRequestMessage>? tweak = null)
    {
        var browser = NewBrowser(factory, ip);
        await browser.FetchCsrfAsync();
        return await browser.SendAsync(HttpMethod.Post, "/api/v1/password/reset", new { email }, tweak: tweak);
    }

    private static async Task<HttpResponseMessage> ConfirmAsync(AuthApiFactory factory, Guid? userId, string? token, string? senha = NovaSenha, string? ip = null)
    {
        var browser = NewBrowser(factory, ip);
        await browser.FetchCsrfAsync();
        return await browser.SendAsync(HttpMethod.Post, "/api/v1/password/reset/confirm", new ResetConfirmBody(userId, token, senha));
    }

    private static async Task<(Guid UserId, string Token, string Link)> LinkAsync(AuthApiFactory factory, string email)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync(factory, email)).StatusCode);
        var mail = (await MailAsync(factory, EmailKind.PasswordResetLink, email))[^1];
        var link = mail.Data["link"];
        var (id, token, _) = ParseResetLink(link);
        return (id, token, link);
    }

    private async Task<long> AuthStatementCountAsync()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(
            "SELECT COALESCE(SUM(calls), 0)::bigint FROM pg_stat_statements WHERE userid = (SELECT oid FROM pg_roles WHERE rolname = 'catalog_auth')");
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Resposta_igual_para_email_existente_inexistente_nao_confirmado_e_desativado_com_o_mesmo_numero_de_consultas()
    {
        await using var factory = new AuthApiFactory(db);
        var existing = AuthHarness.NewEmail();
        var unconfirmed = AuthHarness.NewEmail();
        var disabled = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, existing);
        await AuthHarness.CreateUserAsync(factory, unconfirmed);
        await AuthHarness.CreateUserAsync(factory, disabled);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET email_confirmed = false WHERE email_normalized = @e", ("e", unconfirmed));
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET status = 'disabled' WHERE email_normalized = @e", ("e", disabled));

        await RequestAsync(factory, AuthHarness.NewEmail()); // aquece o anel do Data Protection e as conexões
        await DbWait.QuiesceAsync(db);

        var prints = new Dictionary<string, string>();
        var counts = new Dictionary<string, long>();
        foreach (var (name, email) in new[] { ("existente", existing), ("inexistente", AuthHarness.NewEmail()), ("não confirmado", unconfirmed), ("desativado", disabled) })
        {
            var before = await AuthStatementCountAsync();
            var response = await RequestAsync(factory, email);
            counts[name] = await AuthStatementCountAsync() - before;
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            prints[name] = await Http.FingerprintAsync(response);
        }

        // Critério estrutural (plano): mesmo status, corpo, cabeçalhos E mesmo número de consultas medido NO SERVIDOR. Tempo é só diagnóstico.
        Assert.Single(prints.Values.Distinct());
        Assert.True(counts.Values.Distinct().Count() == 1, "consultas por caminho: " + string.Join("; ", counts.Select(c => $"{c.Key}={c.Value}")));
        Assert.True(counts.Values.First() >= 2); // consulta do usuário + auth_event

        // Só a conta existente, confirmada e ativa recebe o link; as demais, nada (e ninguém vê a diferença na resposta).
        Assert.Single(await MailAsync(factory, EmailKind.PasswordResetLink, existing));
        Assert.Empty(await MailAsync(factory, EmailKind.PasswordResetLink, unconfirmed));
        Assert.Empty(await MailAsync(factory, EmailKind.PasswordResetLink, disabled));
        Assert.DoesNotContain(Outbox(factory).Messages, m => m.Kind == EmailKind.PasswordResetLink && m.To.StartsWith("user", StringComparison.Ordinal) && m.To != existing);
    }

    [Fact]
    public async Task A_resposta_do_reset_nao_espera_o_envio_do_email()
    {
        var sender = new BlockingEmailSender();
        await using var factory = new AuthApiFactory(db, options: new AuthApiOptions
        {
            Services = services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
            },
        });
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        var pending = RequestAsync(factory, email);
        var winner = await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(15)));

        Assert.Same(pending, winner); // a resposta chegou...
        Assert.Equal(HttpStatusCode.Accepted, (await pending).StatusCode);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10)); // ...o despachante chegou a chamar o enviador...
        Assert.Equal(0, sender.Finished);            // ...e o envio SEGUE bloqueado: a resposta não o esperou.

        sender.Release.SetResult();
        Assert.True(await Http.UntilAsync(() => Task.FromResult(sender.Finished == 1), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task O_link_usa_a_URL_base_da_configuracao_mesmo_com_Host_evil_test_e_cabecalhos_de_encaminhamento()
    {
        await using var factory = new AuthApiFactory(db, options: new AuthApiOptions
        {
            Extra = new Dictionary<string, string> { ["AllowedHosts"] = "localhost;evil.test" }, // o Host forjado ATRAVESSA o filtro de hosts
        });
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        var response = await RequestAsync(factory, email, tweak: r =>
        {
            r.Headers.Host = "evil.test";
            r.Headers.TryAddWithoutValidation("X-Forwarded-Host", "evil.test");
            r.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "http");
            r.Headers.TryAddWithoutValidation("Forwarded", "host=evil.test;proto=http");
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var link = Assert.Single(await MailAsync(factory, EmailKind.PasswordResetLink, email)).Data["link"];
        Assert.StartsWith(AuthHarness.ResetBaseUrl + "/redefinir-senha#", link, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.test", link, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(AuthHarness.ResetBaseUrl, ParseResetLink(link).BaseUrl);
    }

    [Fact]
    public async Task Token_expira_em_30_minutos_sem_depender_do_stamp_e_vale_a_29()
    {
        await using var factory = new AuthApiFactory(db);
        var onTime = AuthHarness.NewEmail();
        var late = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, onTime);
        await AuthHarness.CreateUserAsync(factory, late);
        var tokenOnTime = await LinkAsync(factory, onTime);
        var tokenLate = await LinkAsync(factory, late);

        factory.Time.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, tokenOnTime.UserId, tokenOnTime.Token)).StatusCode);

        factory.Time.Advance(TimeSpan.FromMinutes(2)); // 31 min desde a emissão
        var expired = await ConfirmAsync(factory, tokenLate.UserId, tokenLate.Token);
        Assert.Equal((HttpStatusCode)422, expired.StatusCode);
        Assert.Equal("PASSWORD_RESET_INVALID", await Browser.ErrorCodeAsync(expired));

        // O stamp de "late" não mudou: o que recusou foi o PRAZO. Um link novo funciona.
        var fresh = await LinkAsync(factory, late);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, fresh.UserId, fresh.Token)).StatusCode);
    }

    [Fact]
    public async Task Token_e_de_uso_unico_e_todo_defeito_de_token_devolve_o_mesmo_erro()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var other = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var otherId = await AuthHarness.CreateUserAsync(factory, other);
        var (id, token, _) = await LinkAsync(factory, email);
        var tampered = token[..^3] + (token[^3] == 'A' ? 'B' : 'A') + token[^2..];

        var bad = new[]
        {
            await ConfirmAsync(factory, id, tampered),                  // adulterado
            await ConfirmAsync(factory, otherId, token),                // token de OUTRO usuário
            await ConfirmAsync(factory, Guid.NewGuid(), token),         // usuário inexistente
            await ConfirmAsync(factory, id, "nao-e-um-token"),          // lixo
            await ConfirmAsync(factory, id, new string('A', 2000)),     // enorme
        };
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, id, token)).StatusCode);
        var reused = await ConfirmAsync(factory, id, token);             // USADO

        var reference = await Http.FingerprintAsync(bad[0]);
        foreach (var response in bad.Append(reused))
        {
            Assert.Equal((HttpStatusCode)422, response.StatusCode);
            Assert.Equal(reference, await Http.FingerprintAsync(response)); // status, corpo e cabeçalhos idênticos: sem oráculo
        }

        Assert.Equal("PASSWORD_RESET_INVALID", await Browser.ErrorCodeAsync(reused));
    }

    [Fact]
    public async Task Redefinir_rotaciona_o_stamp_derruba_as_sessoes_troca_a_senha_e_avisa_por_email()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var userId = await AuthHarness.CreateUserAsync(factory, email);
        var session = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await session.LoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await session.SessionAsync()).StatusCode);
        var stampBefore = await SecurityStampAsync(db, userId);
        var hashBefore = await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE id = @i", ("i", userId));

        var (id, token, _) = await LinkAsync(factory, email);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, id, token)).StatusCode);

        Assert.NotEqual(stampBefore, await SecurityStampAsync(db, userId));
        Assert.NotEqual(hashBefore, await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE id = @i", ("i", userId)));
        factory.Time.Advance(TimeSpan.FromMinutes(2)); // 1 min do validador + folga (ADR B3 [A]: ≤ 2 min)
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.SessionAsync()).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory).LoginAsync(email, AuthHarness.Senha)).StatusCode); // a senha antiga morreu
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(email, NovaSenha)).StatusCode);
        Assert.Single(await MailAsync(factory, EmailKind.PasswordChanged, email)); // aviso de troca de senha ao titular
    }

    [Fact]
    public async Task Redefinir_nao_confirma_o_email_por_si_so_e_conta_nao_confirmada_nao_recebe_link_nem_aceita_token_forjado()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var userId = await AuthHarness.CreateUserAsync(factory, email);
        await AuthHarness.ExecAsync(db, "UPDATE app_user SET email_confirmed = false WHERE id = @i", ("i", userId));
        var hashBefore = await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE id = @i", ("i", userId));

        Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync(factory, email)).StatusCode);
        Assert.Empty(await MailAsync(factory, EmailKind.PasswordResetLink, email));

        // Mesmo com um token VÁLIDO fabricado direto no UserManager, a confirmação recusa (o reset não vira atalho de confirmação).
        string token;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            token = await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(userId.ToString()))!);
        }

        var response = await ConfirmAsync(factory, userId, token);
        Assert.Equal("PASSWORD_RESET_INVALID", await Browser.ErrorCodeAsync(response));
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT email_confirmed FROM app_user WHERE id = @i", ("i", userId)));
        Assert.Equal(hashBefore, await AuthHarness.ScalarAsync<string>(db, "SELECT password_hash FROM app_user WHERE id = @i", ("i", userId)));
    }

    [Fact]
    public async Task Redefinir_exige_a_politica_de_senha_e_o_token_segue_valido_apos_uma_senha_fraca()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var (id, token, _) = await LinkAsync(factory, email);

        var weak = await ConfirmAsync(factory, id, token, "curta");
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal("VALIDATION_FAILED", await Browser.ErrorCodeAsync(weak));
        Assert.NotNull((await Browser.Json(weak))["fieldErrors"]!["newPassword"]);
        var common = await ConfirmAsync(factory, id, token, email); // a própria identidade
        Assert.Equal(HttpStatusCode.BadRequest, common.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, id, token, NovaSenha)).StatusCode);
    }

    [Fact]
    public async Task Limite_por_IP_devolve_429_com_Retry_After_e_por_identificador_nao_muda_a_resposta_so_deixa_de_enviar()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var ghost = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        // Por identificador: 3/h. Da 4ª em diante a resposta é a MESMA (202), mas nenhum e-mail novo sai; vale igual para inexistente.
        var existingPrints = new List<string>();
        var ghostPrints = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            existingPrints.Add(await Http.FingerprintAsync(await RequestAsync(factory, email))); // IP novo a cada pedido
            ghostPrints.Add(await Http.FingerprintAsync(await RequestAsync(factory, ghost)));
        }

        Assert.Single(existingPrints.Concat(ghostPrints).Distinct());
        Assert.Equal(3, (await MailAsync(factory, EmailKind.PasswordResetLink, email)).Count);

        // Por IP: 5/h; o 6º do mesmo IP recebe 429 com Retry-After, qualquer que seja o e-mail.
        var ip = AuthHarness.NewIp();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync(factory, AuthHarness.NewEmail(), ip)).StatusCode);
        }

        var limited = await RequestAsync(factory, AuthHarness.NewEmail(), ip);
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.Equal("AUTH_RATE_LIMITED", await Browser.ErrorCodeAsync(limited));
        Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture), 1, 3600);
        factory.Time.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1)));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestAsync(factory, AuthHarness.NewEmail(), ip)).StatusCode);
    }

    [Fact]
    public async Task Redefinir_zera_o_bloqueio_de_senha_da_conta()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var ip = AuthHarness.NewIp();
        for (var i = 0; i < 5; i++)
        {
            await NewBrowser(factory, ip).LoginAsync(email, "Wrong-Password-123");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory, ip).LoginAsync(email)).StatusCode); // bloqueado
        var (id, token, _) = await LinkAsync(factory, email);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(factory, id, token, ip: ip)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory, ip).LoginAsync(email, NovaSenha)).StatusCode);
    }

    [Fact]
    public async Task Endpoints_de_senha_exigem_CSRF_e_Origin_e_respondem_com_Cache_Control_private_no_store()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        foreach (var path in new[] { "/api/v1/password/reset", "/api/v1/password/reset/confirm" })
        {
            var noToken = NewBrowser(factory);
            var missing = await noToken.SendAsync(HttpMethod.Post, path, new { email }, withCsrf: false);
            Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
            Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(missing));
            AssertPrivateNoStore(missing);

            var evil = NewBrowser(factory);
            await evil.FetchCsrfAsync();
            evil.Origin = "https://evil.test";
            var cross = await evil.SendAsync(HttpMethod.Post, path, new { email });
            Assert.Equal("ORIGIN_NOT_ALLOWED", await Browser.ErrorCodeAsync(cross));

            var nullOrigin = NewBrowser(factory);
            await nullOrigin.FetchCsrfAsync();
            nullOrigin.Origin = "null";
            Assert.Equal("ORIGIN_NOT_ALLOWED", await Browser.ErrorCodeAsync(await nullOrigin.SendAsync(HttpMethod.Post, path, new { email })));
        }

        var accepted = await RequestAsync(factory, email);
        AssertPrivateNoStore(accepted);
        var invalid = await NewBrowser(factory).SendAsync(HttpMethod.Post, "/api/v1/password/reset/confirm", new ResetConfirmBody(Guid.NewGuid(), "x", NovaSenha), withCsrf: false);
        AssertPrivateNoStore(invalid);
        var validation = await RequestAsync(factory, "   ");
        Assert.Equal(HttpStatusCode.BadRequest, validation.StatusCode);
        AssertPrivateNoStore(validation);
        var unprocessable = await ConfirmAsync(factory, Guid.NewGuid(), "x");
        Assert.Equal((HttpStatusCode)422, unprocessable.StatusCode);
        AssertPrivateNoStore(unprocessable);
    }

    [Fact]
    public async Task Logs_nao_contem_senha_token_link_nem_email_no_fluxo_de_redefinicao()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);

        var (id, token, link) = await LinkAsync(factory, email);
        await ConfirmAsync(factory, id, "x" + token); // falha
        await ConfirmAsync(factory, id, token, "Unique-Sentinel-Pass-5150");
        await DrainAsync(factory);

        var output = factory.Logs.Output;
        Assert.DoesNotContain(token, output, StringComparison.Ordinal);
        Assert.DoesNotContain(link, output, StringComparison.Ordinal);
        Assert.DoesNotContain("Unique-Sentinel-Pass-5150", output, StringComparison.Ordinal);
        Assert.DoesNotContain(email, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("redefinir-senha", output, StringComparison.OrdinalIgnoreCase);
        // O "e-mail simulado" registra só o tipo.
        Assert.Contains("PasswordResetLink", output, StringComparison.Ordinal);
    }
}
