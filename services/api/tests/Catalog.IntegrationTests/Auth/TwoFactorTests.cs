using System.Net;
using System.Security.Cryptography;
using System.Text;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Domain.Authentication;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S5a: 2º fator TOTP (ADR a, I2): cadastro, chave protegida, anti-reuso, lockout próprio, recuperação, desativação e regeneração.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TwoFactorTests(DatabaseFixture db)
{
    private const string Wrong = "000000";

    private static string WrongCodeFor(AuthApiFactory factory, string secret)
    {
        // Um código que NÃO é válido em nenhum passo da tolerância (±1).
        var valid = Enumerable.Range(-1, 3).Select(o => CodeNow(factory, secret, o)).ToHashSet();
        return valid.Contains(Wrong) ? "000001" : Wrong;
    }

    [Fact]
    public async Task Cadastro_exige_reautenticacao_confirma_com_o_primeiro_codigo_e_a_chave_nao_esta_em_texto_no_banco()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        var userId = await AuthHarness.CreateUserAsync(factory, email);
        var browser = NewBrowser(factory);
        await browser.LoginAsync(email);

        // Sem reautenticação recente: 401 AUTH_REAUTH_REQUIRED, nada gravado.
        var denied = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/setup");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(denied));
        Assert.Null(await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", userId)));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.ReauthAsync()).StatusCode);
        var setup = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/setup");
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        AssertPrivateNoStore(setup);
        var body = await Browser.Json(setup);
        var secret = (string)body["secret"]!;
        var uri = (string)body["otpAuthUri"]!;
        Assert.StartsWith("otpauth://totp/", uri, StringComparison.Ordinal);
        Assert.Contains("secret=" + secret, uri, StringComparison.Ordinal);
        Assert.Contains("algorithm=SHA1&digits=6&period=30", uri, StringComparison.Ordinal);
        Assert.True(Base32.TryDecode(secret, out var raw));
        Assert.Equal(20, raw.Length);

        // Pendente (ainda NÃO vale): o 2º fator não está ativo e o login segue sem pedir código.
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE id = @i", ("i", userId)));

        // CHAVE PROTEGIDA: consulta direta ao banco. Nem o base32, nem os bytes (em hex/base64/base64url) aparecem na coluna.
        var stored = (await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", userId)))!;
        Assert.StartsWith("CfDJ8", stored, StringComparison.Ordinal); // cabeçalho do payload do Data Protection (base64url)
        Assert.DoesNotContain(secret, stored, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(raw), stored, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(raw), stored, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'), stored, StringComparison.Ordinal);
        var decoded = Convert.FromBase64String(stored.Replace('-', '+').Replace('_', '/').PadRight((stored.Length + 3) / 4 * 4, '='));
        Assert.False(decoded.AsSpan().IndexOf(raw) >= 0, "os bytes da chave aparecem no payload decodificado");

        var wrong = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/confirm", new { code = WrongCodeFor(factory, secret) });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(wrong));

        var stampBefore = await SecurityStampAsync(db, userId);
        var confirm = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/confirm", new { code = CodeNow(factory, secret) });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        AssertPrivateNoStore(confirm);
        var codes = ((System.Text.Json.Nodes.JsonArray)(await Browser.Json(confirm))["recoveryCodes"]!).Select(c => (string)c!).ToArray();
        Assert.Equal(10, codes.Length);
        Assert.All(codes, c => Assert.Matches("^[A-Z2-7]{5}-[A-Z2-7]{5}$", c));
        Assert.Equal(10, codes.Distinct().Count());

        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE id = @i", ("i", userId)));
        Assert.NotEqual(stampBefore, await SecurityStampAsync(db, userId)); // ativar rotaciona o stamp
        Assert.Single(await MailAsync(factory, EmailKind.MfaEnabled, email)); // aviso por e-mail
        Assert.Equal(HttpStatusCode.OK, (await browser.SessionAsync()).StatusCode); // a sessão que confirmou continua valendo
        Assert.NotNull(await ClaimAsync(browser, "mfa_at_utc")); // e agora leva mfa_at_utc

        // Com o 2º fator ativo, cadastrar de novo é recusado (não sobrescreve a chave).
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ReauthAsync()).StatusCode);
        var again = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/setup");
        Assert.Equal("MFA_STATE_INVALID", await Browser.ErrorCodeAsync(again));
        Assert.Equal(stored, await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @i", ("i", userId)));
    }

    [Fact]
    public async Task Recovery_codes_existem_so_em_hash_com_chave_do_servidor_e_nunca_em_texto()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);

        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT code_hash, used_at FROM mfa_recovery_code WHERE user_id = @u");
        command.Parameters.AddWithValue("u", enrolled.UserId);
        var rows = new List<(byte[] Hash, DateTimeOffset? Used)>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetFieldValue<byte[]>(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1)));
            }
        }

        Assert.Equal(10, rows.Count);
        Assert.All(rows, r => Assert.Null(r.Used));
        var hasher = IdentifierHasher.FromBase64(factory.Options.HmacKey);
        foreach (var code in enrolled.RecoveryCodes)
        {
            var normalized = RecoveryCodes.Normalize(code)!;
            Assert.DoesNotContain(rows, r => r.Hash.AsSpan().IndexOf(Encoding.UTF8.GetBytes(normalized)) >= 0);        // o texto não aparece nem como prefixo/trecho
            Assert.DoesNotContain(rows, r => r.Hash.AsSpan().IndexOf(Encoding.UTF8.GetBytes(code)) >= 0);
            Assert.DoesNotContain(rows, r => r.Hash.AsSpan().SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))); // nem hash simples
            Assert.Contains(rows, r => r.Hash.AsSpan().SequenceEqual(hasher.HashRecoveryCode(enrolled.UserId, normalized))); // é o HMAC do servidor
        }

        // Outra chave de ambiente não reproduz o hash: um vazamento só do banco não permite testar códigos.
        var other = IdentifierHasher.FromBase64(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        Assert.DoesNotContain(rows, r => r.Hash.AsSpan().SequenceEqual(other.HashRecoveryCode(enrolled.UserId, RecoveryCodes.Normalize(enrolled.RecoveryCodes[0])!)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'mfa_recovery_code' AND column_name ILIKE '%code' AND column_name <> 'code_hash'"));
    }

    [Fact]
    public async Task Login_com_2FA_completa_o_cookie_intermediario_e_emite_a_sessao_com_mfa_at_utc()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);

        var browser = NewBrowser(factory);
        var first = await browser.LoginAsync(enrolled.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(first));
        var twoFactorCookie = Assert.Single(browser.LastSetCookies, c => c.StartsWith("__Host-cat.2fa=", StringComparison.Ordinal));
        Assert.Contains("max-age=300", twoFactorCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(browser.Cookies.Keys, k => k == "__Host-cat.sid"); // senha certa NÃO dá sessão

        var second = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code = CodeNow(factory, enrolled.Secret) });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        AssertPrivateNoStore(second);
        Assert.Contains(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(browser.Cookies.Keys, k => k == "__Host-cat.2fa"); // o intermediário some depois do uso
        browser.CsrfToken = (string)(await Browser.Json(second))["requestToken"]!;
        Assert.Equal(HttpStatusCode.OK, (await browser.SessionAsync()).StatusCode);

        // mfa_at_utc gravado = o instante da verificação do 2º fator (relógio injetado).
        var mfaAt = await ClaimAsync(browser, "mfa_at_utc");
        Assert.Equal(factory.Time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), mfaAt);
        Assert.NotNull(await ClaimAsync(browser, "auth_start_utc"));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind = 'two_factor_succeeded' AND user_id = @u", ("u", enrolled.UserId)));

        // Sem o cookie intermediário, o endpoint não faz nada (e responde como sessão expirada, sem oráculo).
        var anonymous = NewBrowser(factory);
        await anonymous.FetchCsrfAsync();
        var none = await anonymous.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code = CodeNow(factory, enrolled.Secret) });
        Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(none));
    }

    [Fact]
    public async Task Mesmo_codigo_TOTP_no_mesmo_passo_e_recusado_e_o_codigo_do_passo_seguinte_vale()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var code = CodeNow(factory, enrolled.Secret);

        var (ok, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, code);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var (replay, browser) = await LoginWithSecondFactorAsync(factory, enrolled.Email, code); // MESMO código, MESMO passo
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(replay));
        Assert.DoesNotContain(browser.Cookies.Keys, k => k == "__Host-cat.sid");

        // Nem um código de passo ANTERIOR ao último aceito (a tolerância não reabre o passado).
        var (past, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret, stepOffset: -1));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(past));

        NextStep(factory);
        var (next, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret));
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    [Fact]
    public async Task Cinco_codigos_errados_bloqueiam_o_2o_fator_por_15_minutos_e_o_lockout_e_independente_do_de_senha()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var ip = AuthHarness.NewIp();
        var browser = NewBrowser(factory, ip);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await browser.LoginAsync(enrolled.Email)));
        var wrong = WrongCodeFor(factory, enrolled.Secret);

        for (var i = 0; i < 5; i++)
        {
            var response = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody(wrong));
            Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(response));
        }

        // BLOQUEADO: nem o código certo vale, com a MESMA resposta de um código errado.
        var blockedRight = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code = CodeNow(factory, enrolled.Secret) });
        var blockedWrong = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody(wrong));
        Assert.Equal(await Http.FingerprintAsync(blockedWrong), await Http.FingerprintAsync(blockedRight));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(blockedRight));
        Assert.Single(await MailAsync(factory, EmailKind.SecondFactorLocked, enrolled.Email)); // aviso ao titular

        // O login por SENHA não foi bloqueado por isso (segue chegando em AUTH_MFA_REQUIRED, não em AUTH_INVALID_CREDENTIALS)...
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await NewBrowser(factory).LoginAsync(enrolled.Email)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM auth_event WHERE kind IN ('login_failed','login_blocked') AND user_id = @u", ("u", enrolled.UserId)));

        // O cookie intermediário vale 5 min: depois disso um novo login por senha o renova; o bloqueio do 2º fator é por USUÁRIO e segue valendo.
        factory.Time.Advance(TimeSpan.FromMinutes(14));
        var (still, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(still)); // 14 min: segue bloqueado, com o código CERTO
        factory.Time.Advance(TimeSpan.FromMinutes(2)); // 16 min
        var (after, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret));
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task Lockout_de_senha_nao_bloqueia_o_2o_fator_e_o_inverso()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var goodIp = AuthHarness.NewIp();
        var badIp = AuthHarness.NewIp();
        var browser = NewBrowser(factory, goodIp);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(await browser.LoginAsync(enrolled.Email))); // cookie intermediário

        // 5 senhas erradas de OUTRO IP bloqueiam o par (e-mail, IP ruim)...
        for (var i = 0; i < 5; i++)
        {
            await NewBrowser(factory, badIp).LoginAsync(enrolled.Email, "Wrong-Password-123");
        }

        // ...e o 2º fator de quem já tem o cookie segue funcionando (contagem própria, chave própria).
        var second = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code = CodeNow(factory, enrolled.Secret) });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task Recovery_code_funciona_uma_vez_conta_no_lockout_do_2o_fator_e_avisa_por_email()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        var code = enrolled.RecoveryCodes[0];

        var (ok, browser) = await LoginWithSecondFactorAsync(factory, enrolled.Email, code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal)); // formato tolerante
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SessionAsync()).StatusCode);
        Assert.NotNull(await ClaimAsync(browser, "mfa_at_utc"));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM mfa_recovery_code WHERE user_id = @u AND used_at IS NOT NULL", ("u", enrolled.UserId)));
        Assert.Single(await MailAsync(factory, EmailKind.RecoveryCodeUsed, enrolled.Email));

        // USO ÚNICO: o mesmo código, de novo, é recusado; outro código do conjunto ainda vale.
        var (again, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, code);
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(again));
        var (other, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, enrolled.RecoveryCodes[1]);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        // Chutar códigos de recuperação conta no MESMO lockout (sem isso seriam 50 bits sem freio).
        var guesser = NewBrowser(factory);
        await guesser.LoginAsync(enrolled.Email);
        for (var i = 0; i < 4; i++)
        {
            await guesser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody("AAAAA-AAAA" + "BCDE"[i]));
        }

        var fifth = await guesser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody("AAAAA-AAAAA"));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(fifth));
        var locked = await guesser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody(enrolled.RecoveryCodes[2]));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(locked)); // bloqueado: nem um código de recuperação certo vale
    }

    [Fact]
    public async Task Desativar_exige_senha_E_segundo_fator_e_rotaciona_o_stamp_e_avisa()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var (login, browser) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        NextStep(factory);
        var good = CodeNow(factory, enrolled.Secret);
        var wrong = WrongCodeFor(factory, enrolled.Secret);

        // Sem senha, sem código, senha errada, código errado: nada muda.
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new CodeBody(good))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new PasswordBody(AuthHarness.Senha))).StatusCode);
        var wrongCredential = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new ProofBody("Wrong-Password-123", good));
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(wrongCredential));
        var badCode = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new ProofBody(AuthHarness.Senha, wrong));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(badCode));
        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE id = @u", ("u", enrolled.UserId)));
        Assert.NotNull(await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @u", ("u", enrolled.UserId)));

        var stampBefore = await SecurityStampAsync(db, enrolled.UserId);
        var disabled = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/disable", new ProofBody(AuthHarness.Senha, good));
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT two_factor_enabled FROM app_user WHERE id = @u", ("u", enrolled.UserId)));
        Assert.Null(await AuthHarness.ScalarAsync<string>(db, "SELECT totp_key_protected FROM app_user WHERE id = @u", ("u", enrolled.UserId)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM mfa_recovery_code WHERE user_id = @u", ("u", enrolled.UserId)));
        Assert.NotEqual(stampBefore, await SecurityStampAsync(db, enrolled.UserId));
        Assert.Single(await MailAsync(factory, EmailKind.MfaDisabled, enrolled.Email));
        Assert.Equal(HttpStatusCode.OK, (await browser.SessionAsync()).StatusCode);

        // Desativado: o login volta a ser só senha.
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser(factory).LoginAsync(enrolled.Email)).StatusCode);
    }

    [Fact]
    public async Task Desativar_e_regenerar_aceitam_um_recovery_code_como_segundo_fator_e_a_regeneracao_invalida_o_conjunto_antigo()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        var (login, browser) = await LoginWithSecondFactorAsync(factory, enrolled.Email, enrolled.RecoveryCodes[0]);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var stampBefore = await SecurityStampAsync(db, enrolled.UserId);
        var regenerated = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/recovery-codes", new ProofBody(AuthHarness.Senha, enrolled.RecoveryCodes[1]));
        Assert.Equal(HttpStatusCode.OK, regenerated.StatusCode);
        AssertPrivateNoStore(regenerated);
        var fresh = ((System.Text.Json.Nodes.JsonArray)(await Browser.Json(regenerated))["recoveryCodes"]!).Select(c => (string)c!).ToArray();
        Assert.Equal(10, fresh.Length);
        Assert.Empty(fresh.Intersect(enrolled.RecoveryCodes));
        Assert.NotEqual(stampBefore, await SecurityStampAsync(db, enrolled.UserId));
        Assert.Single(await MailAsync(factory, EmailKind.RecoveryCodesRegenerated, enrolled.Email));

        var (old, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, enrolled.RecoveryCodes[2]); // do conjunto ANTIGO
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(old));
        var (renewed, _) = await LoginWithSecondFactorAsync(factory, enrolled.Email, fresh[0]);
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);

        // Regenerar sem senha, ou sem 2º fator, falha.
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/recovery-codes", new CodeBody(fresh[1]))).StatusCode);
        var noFactor = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/recovery-codes", new ProofBody(AuthHarness.Senha, Wrong));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(noFactor));
    }

    [Fact]
    public async Task Sessoes_antigas_caem_quando_o_2o_fator_e_ativado_ou_desativado_e_a_que_confirmou_continua()
    {
        await using var factory = new AuthApiFactory(db);
        var email = AuthHarness.NewEmail();
        await AuthHarness.CreateUserAsync(factory, email);
        var other = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await other.LoginAsync(email)).StatusCode); // outro dispositivo
        var actor = NewBrowser(factory);
        await actor.LoginAsync(email);
        await actor.ReauthAsync();
        var secret = (string)(await Browser.Json(await actor.SendAsync(HttpMethod.Post, "/api/v1/mfa/setup")))["secret"]!;
        Assert.Equal(HttpStatusCode.OK, (await actor.SendAsync(HttpMethod.Post, "/api/v1/mfa/confirm", new { code = CodeNow(factory, secret) })).StatusCode);

        factory.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.SessionAsync()).StatusCode); // stamp rotacionado
        Assert.Equal(HttpStatusCode.OK, (await actor.SessionAsync()).StatusCode);
    }

    [Fact]
    public async Task Endpoints_de_2o_fator_exigem_sessao_CSRF_e_Origin_e_nao_vazam_segredo_em_logs()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        NextStep(factory);
        var (login, browser) = await LoginWithSecondFactorAsync(factory, enrolled.Email, CodeNow(factory, enrolled.Secret));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Anônimo: 401 (nenhum endpoint de MFA opera sem sessão).
        var anonymous = NewBrowser(factory);
        await anonymous.FetchCsrfAsync();
        foreach (var path in new[] { "/api/v1/mfa/setup", "/api/v1/mfa/confirm", "/api/v1/mfa/disable", "/api/v1/mfa/recovery-codes" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(HttpMethod.Post, path, new ProofBody("x", "123456"))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(HttpMethod.Get, "/api/v1/mfa")).StatusCode);

        foreach (var path in new[] { "/api/v1/mfa/setup", "/api/v1/mfa/confirm", "/api/v1/mfa/disable", "/api/v1/mfa/recovery-codes", "/api/v1/session/two-factor", "/api/v1/session/reauth" })
        {
            var noToken = await browser.SendAsync(HttpMethod.Post, path, new ProofBody("x", "123456"), withCsrf: false);
            Assert.Equal("CSRF_INVALID", await Browser.ErrorCodeAsync(noToken));
            var origin = browser.Origin;
            browser.Origin = "https://evil.test";
            Assert.Equal("ORIGIN_NOT_ALLOWED", await Browser.ErrorCodeAsync(await browser.SendAsync(HttpMethod.Post, path, new ProofBody("x", "123456"))));
            browser.Origin = origin;
        }

        var status = await browser.SendAsync(HttpMethod.Get, "/api/v1/mfa");
        AssertPrivateNoStore(status);
        var json = await Browser.Json(status);
        Assert.True((bool)json["enabled"]!);
        Assert.Equal(10, (int)json["recoveryCodesRemaining"]!);

        // T13: nada de segredo nos logs (segredo TOTP, códigos de recuperação, código TOTP, senha, e-mail, URI otpauth).
        await DrainAsync(factory);
        var output = factory.Logs.Output;
        Assert.DoesNotContain(enrolled.Secret, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("otpauth", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(enrolled.Email, output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AuthHarness.Senha, output, StringComparison.Ordinal);
        foreach (var code in enrolled.RecoveryCodes)
        {
            Assert.DoesNotContain(code, output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(code.Replace("-", string.Empty, StringComparison.Ordinal), output, StringComparison.OrdinalIgnoreCase);
        }
    }
}
