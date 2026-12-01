using System.Net;
using System.Text.Json.Nodes;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Npgsql;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S5a: privilégios do banco, contrato OpenAPI e ausência de oráculo no 2º fator.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class S5aContractTests(DatabaseFixture db)
{
    [Fact]
    public async Task Catalog_app_nao_le_nada_novo_de_identidade_e_so_catalog_auth_toca_a_tabela_de_recuperacao()
    {
        await using var app = db.AppSource(Route.PgBouncer);
        foreach (var sql in new[]
        {
            "SELECT 1 FROM mfa_recovery_code LIMIT 1",
            "SELECT totp_key_protected FROM app_user LIMIT 1",
            "SELECT totp_last_step FROM app_user LIMIT 1",
            "SELECT lock_level FROM auth_lockout LIMIT 1",
            "INSERT INTO mfa_recovery_code (user_id, code_hash) VALUES (gen_random_uuid(), '\\x00')",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var command = app.CreateCommand(sql);
                await command.ExecuteScalarAsync();
            });
            Assert.Equal("42501", ex.SqlState);
        }

        foreach (var role in new[] { "catalog_app", "catalog_definer", "catalog_retention", "public" })
        {
            Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT has_table_privilege(@r, 'mfa_recovery_code', 'SELECT,INSERT,UPDATE,DELETE')", ("r", role)), role);
        }

        Assert.True(await AuthHarness.ScalarAsync<bool>(db, "SELECT has_table_privilege('catalog_auth', 'mfa_recovery_code', 'SELECT,INSERT,UPDATE,DELETE')"));

        // catalog_auth continua sem NENHUM grant em tabela de tenant (a tabela nova não é de tenant e não tem tenant_id).
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'mfa_recovery_code' AND column_name = 'tenant_id'"));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db,
            "SELECT count(*) FROM information_schema.role_table_grants g WHERE g.grantee = 'catalog_auth' AND g.table_name IN (SELECT table_name FROM information_schema.columns WHERE column_name = 'tenant_id' AND table_schema = 'public')"));
    }

    [Fact]
    public async Task OpenAPI_tem_os_endpoints_novos_sem_exemplos_com_segredo()
    {
        await using var factory = new AuthApiFactory(db);
        var client = factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!.AsObject();

        foreach (var path in new[]
        {
            "/api/v1/password/reset", "/api/v1/password/reset/confirm", "/api/v1/session/two-factor", "/api/v1/session/reauth",
            "/api/v1/mfa", "/api/v1/mfa/setup", "/api/v1/mfa/confirm", "/api/v1/mfa/disable", "/api/v1/mfa/recovery-codes",
        })
        {
            Assert.True(paths.ContainsKey(path), path);
        }

        // T13: nenhum "example"/"examples" em nenhum lugar do contrato (um exemplo de segredo, token ou código vazaria no OpenAPI).
        Assert.Empty(FindKeys(document, "example", "examples", "x-example"));
        var text = document.ToJsonString();
        Assert.DoesNotContain("otpauth://totp/", text, StringComparison.Ordinal);
        Assert.DoesNotContain("redefinir-senha", text, StringComparison.Ordinal);

        // O arquivo commitado é o gerado (o CI faz o mesmo diff).
        var committed = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(RepoPaths.ApiRoot(), "openapi", "catalog-v1.json")))!;
        Assert.Equal(committed["paths"]!.AsObject().Select(p => p.Key).Order(StringComparer.Ordinal), paths.Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    private static List<string> FindKeys(JsonNode? node, params string[] names)
    {
        var found = new List<string>();
        void Walk(JsonNode? current, string path)
        {
            switch (current)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj)
                    {
                        if (names.Contains(key, StringComparer.Ordinal))
                        {
                            found.Add(path + "/" + key);
                        }

                        Walk(value, path + "/" + key);
                    }

                    break;
                case JsonArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        Walk(array[i], path + "/" + i);
                    }

                    break;
            }
        }

        Walk(node, string.Empty);
        return found;
    }

    [Fact]
    public async Task Conta_com_2FA_nao_vira_oraculo_senha_errada_e_inexistente_respondem_igual_e_so_a_senha_certa_revela()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);

        var wrong = await NewBrowser(factory).LoginAsync(enrolled.Email, "Wrong-Password-123");
        var ghost = await NewBrowser(factory).LoginAsync(AuthHarness.NewEmail(), "Wrong-Password-123");
        Assert.Equal(await Http.FingerprintAsync(ghost), await Http.FingerprintAsync(wrong));
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(wrong));

        // Aceito (ADR S3 22): QUEM TEM A SENHA vê AUTH_MFA_REQUIRED + cookie intermediário. Nada além disso: o corpo não traz conta, papel nem estado.
        var right = NewBrowser(factory);
        var response = await right.LoginAsync(enrolled.Email);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("AUTH_MFA_REQUIRED", (string)JsonNode.Parse(body)!["errorCode"]!);
        Assert.DoesNotContain(enrolled.Email, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(enrolled.UserId.ToString(), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("operator", body, StringComparison.OrdinalIgnoreCase);

        // O segundo passo: errado, repetido e bloqueado são IDÊNTICOS (só o código errado de um usuário que já tem a senha).
        var prints = new HashSet<string>();
        for (var i = 0; i < 7; i++)
        {
            prints.Add(await Http.FingerprintAsync(await right.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new CodeBody(i % 2 == 0 ? "000000" : "ABCDE-FGHIJ"))));
        }

        Assert.Single(prints);
        Assert.Equal(HttpStatusCode.Unauthorized, (await right.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code = CodeNow(factory, enrolled.Secret, 1) })).StatusCode);
    }

    [Fact]
    public async Task Excecoes_dos_novos_caminhos_nao_carregam_segredo_na_mensagem()
    {
        await using var factory = new AuthApiFactory(db);
        var enrolled = await EnrollAsync(factory);
        var browser = NewBrowser(factory);
        await browser.LoginAsync(enrolled.Email);

        // Corpo malformado e entrada hostil nos endpoints novos: nunca 500 e nunca eco do valor.
        foreach (var (path, payload) in new[]
        {
            ("/api/v1/session/two-factor", "{\"code\":\"\\uFFFE\\u0000\"}"),
            ("/api/v1/password/reset", "{\"email\":\"a\\uFFFE@b.test\"}"),
            ("/api/v1/password/reset/confirm", "{\"userId\":\"00000000-0000-0000-0000-000000000000\",\"token\":\"\\uFFFF\",\"newPassword\":\"\\uFFFE\"}"),
        })
        {
            await browser.FetchCsrfAsync();
            var response = await browser.SendAsync(HttpMethod.Post, path, tweak: r =>
                r.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
            Assert.True((int)response.StatusCode is >= 400 and < 500 || response.StatusCode == HttpStatusCode.Accepted, path + " " + response.StatusCode);
            Assert.DoesNotContain("INTERNAL_ERROR", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(enrolled.Secret, factory.Logs.Output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SENTINEL", factory.Logs.Output, StringComparison.Ordinal);
    }
}
