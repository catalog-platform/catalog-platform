using System.Net;
using System.Text.RegularExpressions;
using Catalog.Cli;
using Catalog.Domain.Authentication;
using Catalog.IntegrationTests.Database;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>Leitor que responde ao prompt da CLI com o código TOTP calculado a partir do segredo que a própria CLI imprimiu.</summary>
internal sealed partial class TotpFromOutputReader(StringWriter output, Func<string, string> codeFor) : TextReader
{
    public int Reads { get; private set; }

    public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        Reads++;
        var match = SecretLine().Match(output.ToString());
        return ValueTask.FromResult<string?>(match.Success ? codeFor(match.Groups[1].Value) : "000000");
    }

    [GeneratedRegex(@"segredo \(base32\): ([A-Z2-7]+)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SecretLine();
}

/// <summary>
/// S5a: MFA obrigatório do operador. O ÚNICO caminho de cadastro é a CLI (<c>enroll-mfa</c>, com acesso à infraestrutura); a API nunca dá
/// sessão a operador sem 2º fator e nenhuma rota promove ou cadastra operador.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class OperatorMfaTests(DatabaseFixture db)
{
    private IConfiguration CliConfig() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:CatalogAuth"] = db.ConnectionString("catalog_auth", Route.Direct),
        ["Auth:IdentifierHmacKey"] = AuthKeys.Shared.Hmac,
        ["DataProtection:Ring"] = "test-a",
        ["DataProtection:MasterKey"] = AuthKeys.Shared.Master,
    }).Build();

    private static AuthApiFactory FactoryAtSystemClock(DatabaseFixture db) => new(db, new FakeTimeProvider(TimeProvider.System.GetUtcNow()));

    private async Task<string> CreateOperatorAsync(string senha = AuthHarness.Senha)
    {
        var email = AuthHarness.NewEmail();
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, await CliApp.RunAsync(["create-user", "--email", email, "--operator"], new StringReader(senha + "\n"), output, error, CliConfig(), true, CancellationToken.None));
        return email;
    }

    [Fact]
    public async Task Operador_sem_MFA_nao_tem_sessao_nem_cookie_algum_e_nenhuma_rota_o_cadastra_sem_a_CLI()
    {
        await using var factory = FactoryAtSystemClock(db);
        var email = await CreateOperatorAsync();

        var browser = NewBrowser(factory);
        var login = await browser.LoginAsync(email);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(login));
        Assert.DoesNotContain(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal) || c.StartsWith("__Host-cat.2fa=", StringComparison.Ordinal));

        // Sem sessão não há como chamar nenhum endpoint de MFA (a "porta" de cadastro): todos recusam anônimo.
        foreach (var path in new[] { "/api/v1/mfa/setup", "/api/v1/mfa/confirm" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SendAsync(HttpMethod.Post, path, new CodeBody("123456"))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SendAsync(HttpMethod.Post, "/api/v1/session/reauth", new PasswordBody(AuthHarness.Senha))).StatusCode);

        // O 2º passo sem o cookie intermediário também não vira sessão.
        var twoFactor = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody("123456"));
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(twoFactor));
        Assert.DoesNotContain(browser.Cookies.Keys, k => k == "__Host-cat.sid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SessionAsync()).StatusCode);

        // Redefinir a senha do operador (pelo e-mail) não abre sessão: o login continua exigindo o 2º fator, que ele não tem.
        var resetUser = NewBrowser(factory);
        await resetUser.FetchCsrfAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await resetUser.SendAsync(HttpMethod.Post, "/api/v1/password/reset", new { email })).StatusCode);
        var mail = (await MailAsync(factory, Catalog.Application.Email.EmailKind.PasswordResetLink, email))[^1];
        var (id, token, _) = ParseResetLink(mail.Data["link"]);
        var confirm = await resetUser.SendAsync(HttpMethod.Post, "/api/v1/password/reset/confirm", new ResetConfirmBody(id, token, "Brand-New-Horse-Staple-77"));
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        Assert.DoesNotContain(resetUser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        var after = NewBrowser(factory);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await after.LoginAsync(email, "Brand-New-Horse-Staple-77")));
        Assert.DoesNotContain(after.LastSetCookies, c => c.StartsWith("__Host-cat.", StringComparison.Ordinal) && !c.StartsWith("__Host-cat.csrf=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CLI_enroll_mfa_cadastra_o_operador_mostra_segredo_e_codigos_uma_vez_e_o_operador_entra_com_mfa_at_utc()
    {
        await using var factory = FactoryAtSystemClock(db);
        var email = await CreateOperatorAsync();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var reader = new TotpFromOutputReader(output, secret => CodeAt(secret, TimeProvider.System.GetUtcNow()));

        var code = await CliApp.RunAsync(["enroll-mfa", "--email", email], reader, output, error, CliConfig(), true, CancellationToken.None);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error.ToString());
        var text = output.ToString();
        var secret = Regex.Match(text, @"segredo \(base32\): ([A-Z2-7]+)").Groups[1].Value;
        var recovery = Regex.Matches(text, @"^ +([A-Z2-7]{5}-[A-Z2-7]{5})\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(10, recovery.Length);
        Assert.Equal(2, Regex.Count(text, Regex.Escape(secret))); // só na linha "segredo" e na URI otpauth (uma vez em cada), nunca mais
        Assert.Contains("otpauth://totp/", text, StringComparison.Ordinal);
        Assert.Equal(1, reader.Reads);

        // Persistência: ativo, chave PROTEGIDA (nunca o segredo em texto) e códigos só em hash.
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE email_normalized = @e", ("e", email)));
        var stored = (await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE email_normalized = @e", ("e", email)))!;
        Assert.StartsWith("CfDJ8", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, stored, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM mfa_recovery_code c JOIN app_user u ON u.id = c.user_id WHERE u.email_normalized = @e AND octet_length(c.code_hash) = 32", ("e", email)));

        // O operador agora entra: senha -> cookie intermediário -> código -> sessão com platform_role E mfa_at_utc.
        NextStep(factory);
        var (second, browser) = await LoginWithSecondFactorAsync(factory, email, CodeNow(factory, secret));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("operator", await ClaimAsync(browser, "platform_role"));
        Assert.Equal(factory.Time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), await ClaimAsync(browser, "mfa_at_utc"));
        var session = await Browser.Json(await browser.SessionAsync());
        Assert.True((bool)session["isOperator"]!);

        // Operador não desativa o próprio MFA (obrigatório), nem com senha e código certos.
        NextStep(factory);
        var disable = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new ProofBody(AuthHarness.Senha, CodeNow(factory, secret)));
        Assert.Equal("MFA_STATE_INVALID", await Browser.ErrorCodeAsync(disable));
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE email_normalized = @e", ("e", email)));

        // Sessão de operador: ociosidade de 15 min (S3) segue valendo.
        factory.Time.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SessionAsync()).StatusCode);
    }

    [Fact]
    public async Task CLI_enroll_mfa_recusa_segredo_por_argumento_codigo_errado_ativo_sem_replace_e_usuario_inexistente()
    {
        var email = await CreateOperatorAsync();
        using var output = new StringWriter();
        using var error = new StringWriter();

        // Argumento extra (inclusive qualquer "segredo"): recusado, sem eco do valor.
        Assert.Equal(2, await CliApp.RunAsync(["enroll-mfa", "--email", email, "--secret", "JBSWY3DPEHPK3PXP"], new StringReader(string.Empty), output, error, CliConfig(), true, CancellationToken.None));
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", output.ToString() + error.ToString(), StringComparison.Ordinal);

        Assert.Equal(1, await CliApp.RunAsync(["enroll-mfa", "--email", AuthHarness.NewEmail()], new StringReader(string.Empty), output, error, CliConfig(), true, CancellationToken.None));

        // Código errado: nada é ativado e nenhum segredo pendente fica órfão.
        using var wrongOut = new StringWriter();
        using var wrongErr = new StringWriter();
        Assert.Equal(1, await CliApp.RunAsync(["enroll-mfa", "--email", email], new StringReader("000000"), wrongOut, wrongErr, CliConfig(), true, CancellationToken.None));
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE email_normalized = @e", ("e", email)));
        Assert.Null(await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE email_normalized = @e", ("e", email)));
        Assert.DoesNotContain("recuperação", wrongOut.ToString(), StringComparison.OrdinalIgnoreCase);

        // Cadastra; de novo sem --replace é recusado; com --replace troca e derruba as sessões (stamp).
        using var okOut = new StringWriter();
        var reader = new TotpFromOutputReader(okOut, secret => CodeAt(secret, TimeProvider.System.GetUtcNow()));
        Assert.Equal(0, await CliApp.RunAsync(["enroll-mfa", "--email", email], reader, okOut, new StringWriter(), CliConfig(), true, CancellationToken.None));
        var id = await AuthHarness.ScalarAsync<Guid>(db, "SELECT id FROM app_user WHERE email_normalized = @e", ("e", email));
        var firstKey = await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", id));
        using var again = new StringWriter();
        using var againErr = new StringWriter();
        Assert.Equal(1, await CliApp.RunAsync(["enroll-mfa", "--email", email], new StringReader(string.Empty), again, againErr, CliConfig(), true, CancellationToken.None));
        Assert.Contains("--replace", againErr.ToString(), StringComparison.Ordinal);
        Assert.Equal(firstKey, await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", id)));

        // Troca atômica: --replace com código ERRADO não apaga o 2º fator antigo, não rotaciona o stamp e não conta no lockout do titular.
        var stampBeforeBad = await SecurityStampAsync(db, id);
        using var badOut = new StringWriter();
        using var badErr = new StringWriter();
        Assert.Equal(1, await CliApp.RunAsync(["enroll-mfa", "--email", email, "--replace"], new StringReader("000000"), badOut, badErr, CliConfig(), true, CancellationToken.None));
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE id = @i", ("i", id)));
        Assert.Equal(firstKey, await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", id)));
        Assert.Equal(10L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM mfa_recovery_code WHERE user_id = @i AND used_at IS NULL", ("i", id)));
        Assert.Equal(stampBeforeBad, await SecurityStampAsync(db, id));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE user_id = @i AND kind IN ('two_factor_failed','two_factor_blocked')", ("i", id)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_lockout WHERE identifier_hash = @h", ("h", Catalog.Application.Auth.IdentifierHasher.FromBase64(AuthKeys.Shared.Hmac).HashTwoFactor(id))));

        var stamp = await SecurityStampAsync(db, id);
        using var replaceOut = new StringWriter();
        var replaceReader = new TotpFromOutputReader(replaceOut, secret => CodeAt(secret, TimeProvider.System.GetUtcNow().AddSeconds(30)));
        var replaced = await CliApp.RunAsync(["enroll-mfa", "--email", email, "--replace"], replaceReader, replaceOut, new StringWriter(), CliConfig(), true, CancellationToken.None);
        Assert.Equal(0, replaced);
        Assert.NotEqual(firstKey, await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", id)));
        Assert.NotEqual(stamp, await SecurityStampAsync(db, id));
    }

    private static string CodeAt(string secretBase32, DateTimeOffset at)
    {
        Assert.True(Base32.TryDecode(secretBase32, out var secret));
        return Totp.Compute(secret, Totp.StepOf(at));
    }
}
