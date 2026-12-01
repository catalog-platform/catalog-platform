using System.Net;
using System.Text.Json.Nodes;
using Catalog.Application.Email;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Catalog.IntegrationTests.Tenants;
using Microsoft.Extensions.Time.Testing;
using static Catalog.IntegrationTests.Auth.IdentityHarness;
using static Catalog.IntegrationTests.Platform.PlatformHarness;

namespace Catalog.IntegrationTests.Platform;

/// <summary>S5c: ciclo de vida do tenant e domínios (T1, T7, T8, T21): quem pode, auditoria, expiração, isolamento e propagação do NOTIFY.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantLifecycleTests(DatabaseFixture db)
{
    private const string Platform = "/api/v1/platform";
    private const string OwnDomains = "/api/v1/tenant/domains";
    private const string Errado = "valor-que-nao-bate-com-o-dns";

    private static string Slug() => PublicDb.Unique("loja");

    private static string Host(string prefix = "loja") => $"{prefix}-{Guid.NewGuid():N}.exemplo.com.br";

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response) => await Browser.Json(response);

    private static async Task<Guid> CreateTenantViaApiAsync(Browser op, string? slug = null)
    {
        var response = await op.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug = slug ?? Slug(), displayName = "Loja de Teste" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Guid.Parse((string)(await BodyAsync(response))["id"]!);
    }

    private static async Task<(Guid Id, string Token)> RegisterAsync(Browser client, string path, string host)
    {
        var response = await client.SendAsync(HttpMethod.Post, path, new { hostname = host });
        Assert.True(response.StatusCode == HttpStatusCode.Created, response.StatusCode + " " + await response.Content.ReadAsStringAsync());
        var json = await BodyAsync(response);
        Assert.Equal("pending", (string)json["status"]!);
        Assert.Equal("_catalog-verify." + host, (string)json["txtName"]!);
        return (Guid.Parse((string)json["id"]!), (string)json["txtValue"]!);
    }

    private Task<long> PlatformAuditAsync(string action, Guid tenant) =>
        AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_audit_log WHERE action = @a AND target_tenant_id = @t", ("a", action), ("t", tenant));

    [Fact]
    public async Task Operador_cria_lista_suspende_e_reativa_tenant_com_auditoria_e_conflito_de_slug()
    {
        await using var factory = NewFactory(db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var slug = Slug();

        var tenant = await CreateTenantViaApiAsync(browser, slug);
        Assert.Equal(1L, await PlatformAuditAsync("tenant.created", tenant));
        Assert.Equal("active", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant WHERE id = @t", ("t", tenant)));

        // Slug repetido (mesmo em maiúsculas não passa na validação; em minúsculas colide no índice único).
        var duplicate = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug, displayName = "Outra" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("CONFLICT", await Browser.ErrorCodeAsync(duplicate));
        foreach (var bad in new[] { "", "Maiuscula", "com espaco", "-inicio", "fim-", new string('a', 64), "a_b" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug = bad, displayName = "X" })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug = Slug(), displayName = "  " })).StatusCode);

        var listed = (JsonArray)(await BodyAsync(await browser.SendAsync(HttpMethod.Get, $"{Platform}/tenants")))["items"]!;
        Assert.Contains(listed, i => (string)i!["slug"]! == slug);

        var suspended = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/suspend");
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal("suspended", (string)(await BodyAsync(suspended))["status"]!);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/suspend")).StatusCode); // já suspenso
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/reactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/reactivate")).StatusCode); // já ativo
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{Guid.NewGuid()}/suspend")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/nao-e-guid/suspend")).StatusCode);

        // offboarding nunca é tocado por aqui.
        await AuthHarness.ExecAsync(db, "UPDATE tenant SET status = 'offboarding' WHERE id = @t", ("t", tenant));
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/reactivate")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/suspend")).StatusCode);

        Assert.Equal(1L, await PlatformAuditAsync("tenant.suspended", tenant));
        Assert.Equal(1L, await PlatformAuditAsync("tenant.reactivated", tenant));
    }

    [Fact]
    public async Task So_operador_com_2o_fator_recente_executa_e_owner_editor_e_anonimo_nao_alcancam_a_plataforma()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var tenant = await CreateTenantViaApiAsync(browser);
        var (domainId, token) = await RegisterAsync(browser, $"{Platform}/tenants/{world.TenantA}/domains", Host());

        var routes = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, $"{Platform}/tenants", null),
            (HttpMethod.Post, $"{Platform}/tenants", new { slug = Slug(), displayName = "X" }),
            (HttpMethod.Post, $"{Platform}/tenants/{tenant}/suspend", null),
            (HttpMethod.Post, $"{Platform}/tenants/{tenant}/reactivate", null),
            (HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email = "dono@example.test" }),
            (HttpMethod.Get, $"{Platform}/tenants/{tenant}/domains", null),
            (HttpMethod.Post, $"{Platform}/tenants/{tenant}/domains", new { hostname = Host() }),
            (HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token }),
            (HttpMethod.Post, $"{Platform}/domains/{domainId}/remove", null),
        };

        // Dono e editor da loja (e o dono é dono: isso não vale nada de plataforma).
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var editor = await TenantHarness.LoginAsync(factory, world.EditorA);
        foreach (var (method, path, body) in routes)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(method, path, body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await editor.SendAsync(method, path, body)).StatusCode);
            Assert.True((await NewBrowser(factory).SendAsync(method, path, body)).StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        }

        // Operador com o 2º fator vencido: 401 AUTH_MFA_REQUIRED em TODAS; renovar libera.
        factory.Time.Advance(TimeSpan.FromMinutes(11));
        foreach (var (method, path, body) in routes)
        {
            var denied = await browser.SendAsync(method, path, body);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(denied));
        }

        NextStep(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/mfa/verify", new CodeBody(CodeNow(factory, op.Secret)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, $"{Platform}/tenants")).StatusCode);
    }

    [Fact]
    public async Task Convite_do_primeiro_owner_vai_so_por_e_mail_exige_tenant_sem_owner_e_respeita_o_limite()
    {
        await using var factory = NewFactory(db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var tenant = await CreateTenantViaApiAsync(browser);
        var email = AuthHarness.NewEmail();

        var response = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var mail = await MailAsync(factory, EmailKind.OwnerInvitation, email);
        var link = mail.Single().Data["link"];
        var token = link[(link.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
        Assert.StartsWith(AuthHarness.ResetBaseUrl + "/convite#token=", link, StringComparison.Ordinal);
        Assert.DoesNotContain(token, raw, StringComparison.Ordinal); // a resposta HTTP não traz o token
        Assert.DoesNotContain(token, factory.Logs.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(email, factory.Logs.Output, StringComparison.OrdinalIgnoreCase);

        // No banco só o hash (32 bytes), papel owner, 7 dias, convidado pelo operador; o e-mail não vai ao audit.
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_invitation WHERE tenant_id = @t AND role = 'owner' AND octet_length(token_hash) = 32 AND invited_by = @u AND expires_at > now() + interval '6 days'", ("t", tenant), ("u", op.Id)));
        Assert.Equal(1L, await PlatformAuditAsync("tenant.owner_invited", tenant));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_audit_log WHERE target_tenant_id = @t AND metadata_safe::text ILIKE '%@%'", ("t", tenant)));

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email = "nao-e-email" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{Guid.NewGuid()}/owner-invitations", new { email = AuthHarness.NewEmail() })).StatusCode);

        // Limite de 3 pendentes: o 4º é 422.
        Assert.Equal(HttpStatusCode.Accepted, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email = AuthHarness.NewEmail() })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email = AuthHarness.NewEmail() })).StatusCode);
        var fourth = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/owner-invitations", new { email = AuthHarness.NewEmail() });
        Assert.Equal((HttpStatusCode)422, fourth.StatusCode);
        Assert.Equal("LIMIT_REACHED", await Browser.ErrorCodeAsync(fourth));

        // Tenant com owner ativo (ou suspenso) não recebe o "primeiro owner".
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var withOwner = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{world.TenantA}/owner-invitations", new { email = AuthHarness.NewEmail() });
        Assert.Equal(HttpStatusCode.Conflict, withOwner.StatusCode);
        Assert.Equal("STATE_INVALID", await Browser.ErrorCodeAsync(withOwner));
        var other = await CreateTenantViaApiAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{other}/suspend")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{other}/owner-invitations", new { email = AuthHarness.NewEmail() })).StatusCode);
    }

    [Fact]
    public async Task Dominio_do_operador_nasce_pending_so_guarda_o_hash_verifica_com_o_token_e_o_host_so_resolve_depois()
    {
        await using var factory = TenantHarness.WithListener(db, new FakeTimeProvider(TimeProvider.System.GetUtcNow()));
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var tenant = await CreateTenantViaApiAsync(browser);
        var key = await PublicDb.CreateServiceClientAsync(db);
        var client = factory.CreateClient();
        var host = Host();

        var (domainId, token) = await RegisterAsync(browser, $"{Platform}/tenants/{tenant}/domains", host);
        Assert.Equal(1L, await PlatformAuditAsync("domain.registered", tenant));

        // O banco guarda só o SHA-256; o token não aparece em coluna alguma nem em log.
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_domain WHERE id = @d AND status = 'pending' AND octet_length(verification_token_hash) = 32 AND verification_expires_at > now() + interval '6 days' AND verified_at IS NULL AND NOT is_primary", ("d", domainId)));
        Assert.Equal(0L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_domain d WHERE d::text LIKE '%' || @tk || '%'", ("tk", token)));
        Assert.DoesNotContain(token, factory.Logs.Output, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.SiteAsync(client, key, host)).StatusCode); // pending não resolve (T1)

        // Token errado: 422 e continua pending; sem token: 400.
        var wrong = await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token = Errado });
        Assert.Equal((HttpStatusCode)422, wrong.StatusCode);
        Assert.Equal("DOMAIN_VERIFICATION_FAILED", await Browser.ErrorCodeAsync(wrong));
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token = "" })).StatusCode);
        Assert.Equal("pending", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainId)));
        Assert.Equal(1L, await PlatformAuditAsync("domain.verify_failed", tenant));
        Assert.Equal(HttpStatusCode.NotFound, (await Http.SiteAsync(client, key, host)).StatusCode);

        var verified = await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token });
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        var json = await BodyAsync(verified);
        Assert.Equal("verified", (string)json["status"]!);
        Assert.True((bool)json["isPrimary"]!); // primeiro verificado vira o primário
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_domain WHERE id = @d AND verified_by = @u AND verification_token_hash IS NULL AND verified_at IS NOT NULL", ("d", domainId), ("u", op.Id)));
        Assert.Equal(1L, await PlatformAuditAsync("domain.verified", tenant));

        // Token de uso único: de novo = 404 (já não é pending).
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token })).StatusCode);

        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, host) == HttpStatusCode.OK, TimeSpan.FromSeconds(5)), "domínio verificado deveria resolver em instantes (NOTIFY)");

        // Suspender: o host dá 404 em <= 5 s (NOTIFY); reativar volta a servir.
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/suspend")).StatusCode);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(5)), "suspenso deveria dar 404");
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/reactivate")).StatusCode);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, host) == HttpStatusCode.OK, TimeSpan.FromSeconds(5)), "reativado deveria voltar a servir");

        // Remover libera o host e o hostname.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/remove")).StatusCode);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(5)), "removido deveria dar 404");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/remove")).StatusCode); // estado final
        Assert.Equal(1L, await PlatformAuditAsync("domain.removed", tenant));
        await RegisterAsync(browser, $"{Platform}/tenants/{tenant}/domains", host); // o hostname voltou a ficar livre
    }

    [Fact]
    public async Task Hostname_duplicado_entre_tenants_e_Unicode_x_punycode_dao_409_e_hosts_proibidos_dao_400()
    {
        await using var factory = NewFactory(db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var a = await CreateTenantViaApiAsync(browser);
        var b = await CreateTenantViaApiAsync(browser);
        var host = Host();

        await RegisterAsync(browser, $"{Platform}/tenants/{a}/domains", host);
        foreach (var tenant in new[] { a, b })
        {
            var duplicate = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{tenant}/domains", new { hostname = host.ToUpperInvariant() });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal("CONFLICT", await Browser.ErrorCodeAsync(duplicate));
        }

        var unicode = $"bücher-{Guid.NewGuid():N}"[..20] + ".exemplo.com.br";
        var created = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{a}/domains", new { hostname = unicode });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var puny = (string)(await BodyAsync(created))["hostname"]!;
        Assert.StartsWith("xn--", puny, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{b}/domains", new { hostname = puny })).StatusCode);

        foreach (var forbidden in new[] { "localhost", "intranet", "127.0.0.1", "0x7f.1", "loja.local", "loja.exemplo.com:8080", "аpple.com", "сор.com", "a.com, b.com", "xn--a.exemplo.com" })
        {
            var denied = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{a}/domains", new { hostname = forbidden });
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
            Assert.Equal("VALIDATION_FAILED", await Browser.ErrorCodeAsync(denied));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{Guid.NewGuid()}/domains", new { hostname = Host() })).StatusCode);
    }

    [Fact]
    public async Task Pending_vence_em_7_dias_nao_verifica_e_libera_o_hostname_para_outro_tenant()
    {
        await using var factory = NewFactory(db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var a = await CreateTenantViaApiAsync(browser);
        var b = await CreateTenantViaApiAsync(browser);
        var host = Host();

        var (domainId, token) = await RegisterAsync(browser, $"{Platform}/tenants/{a}/domains", host);
        await AuthHarness.ExecAsync(db, "UPDATE tenant_domain SET verification_expires_at = now() - interval '1 minute' WHERE id = @d", ("d", domainId));

        // Vencido: a verificação com o token CERTO falha igual a token errado (sem oráculo) e o domínio vira removed.
        var expired = await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token });
        Assert.Equal((HttpStatusCode)422, expired.StatusCode);
        Assert.Equal("DOMAIN_VERIFICATION_FAILED", await Browser.ErrorCodeAsync(expired));
        Assert.Equal("removed", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainId)));
        Assert.Equal(1L, await PlatformAuditAsync("domain.expired", a));
        await RegisterAsync(browser, $"{Platform}/tenants/{b}/domains", host); // B fica com o hostname

        // Vencido e NÃO verificado: o pedido de outro libera sozinho (anti-squatting), sem passar pela verificação.
        var host2 = Host();
        var (squatted, _) = await RegisterAsync(browser, $"{Platform}/tenants/{a}/domains", host2);
        await AuthHarness.ExecAsync(db, "UPDATE tenant_domain SET verification_expires_at = now() - interval '1 second' WHERE id = @d", ("d", squatted));
        await RegisterAsync(browser, $"{Platform}/tenants/{b}/domains", host2);
        Assert.Equal("removed", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", squatted)));
    }

    [Fact]
    public async Task Owner_pede_e_cancela_so_do_proprio_tenant_nao_verifica_e_tem_limite_de_pendentes()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var ownerB = await TenantHarness.LoginAsync(factory, world.OwnerB);
        var editor = await TenantHarness.LoginAsync(factory, world.EditorA);
        var host = Host();

        // Editor não tem a permissão; owner sem reautenticação recente recebe AUTH_REAUTH_REQUIRED.
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.SendAsync(HttpMethod.Post, OwnDomains, new { hostname = host })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.SendAsync(HttpMethod.Get, OwnDomains)).StatusCode);
        var stale = NewBrowser(factory);
        await stale.LoginAsync(world.OwnerA.Email);
        Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(await stale.SendAsync(HttpMethod.Post, OwnDomains, new { hostname = Host() })));

        var (domainId, token) = await RegisterAsync(owner, OwnDomains, host);
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM audit_log WHERE tenant_id = @t AND action = 'domain.requested' AND actor_user_id = @u AND entity_id = @d", ("t", world.TenantA), ("u", world.OwnerA.Id), ("d", domainId.ToString())));

        // A listagem do owner traz só o próprio tenant e nunca o token.
        var mine = (JsonArray)(await BodyAsync(await owner.SendAsync(HttpMethod.Get, OwnDomains)))["items"]!;
        Assert.Single(mine);
        Assert.DoesNotContain(token, mine.ToJsonString(), StringComparison.Ordinal);
        Assert.Empty((JsonArray)(await BodyAsync(await ownerB.SendAsync(HttpMethod.Get, OwnDomains)))["items"]!);

        // Owner NÃO verifica nem remove pela plataforma (T8); o owner de B não cancela o pedido de A (404 igual ao inexistente).
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/remove")).StatusCode);
        var foreign = await ownerB.SendAsync(HttpMethod.Post, $"{OwnDomains}/{domainId}/cancel");
        var missing = await ownerB.SendAsync(HttpMethod.Post, $"{OwnDomains}/{Guid.NewGuid()}/cancel");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("TENANT_NOT_FOUND", await Browser.ErrorCodeAsync(foreign));
        Assert.Equal(await Browser.ErrorCodeAsync(missing), await Browser.ErrorCodeAsync(foreign)); // igual ao inexistente
        Assert.Equal("pending", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainId)));

        // O hostname de um pedido pendente de A não pode ser pedido por B (409), e o pedido de A cancela e libera.
        Assert.Equal(HttpStatusCode.Conflict, (await ownerB.SendAsync(HttpMethod.Post, OwnDomains, new { hostname = host })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SendAsync(HttpMethod.Post, $"{OwnDomains}/{domainId}/cancel")).StatusCode);
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM audit_log WHERE tenant_id = @t AND action = 'domain.cancelled' AND entity_id = @d", ("t", world.TenantA), ("d", domainId.ToString())));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.SendAsync(HttpMethod.Post, $"{OwnDomains}/{domainId}/cancel")).StatusCode);
        await RegisterAsync(ownerB, OwnDomains, host);

        // Limite de 5 pendentes por tenant: o 6º é 422 LIMIT_REACHED.
        for (var i = 0; i < 5; i++)
        {
            await RegisterAsync(owner, OwnDomains, Host());
        }

        var sixth = await owner.SendAsync(HttpMethod.Post, OwnDomains, new { hostname = Host() });
        Assert.Equal((HttpStatusCode)422, sixth.StatusCode);
        Assert.Equal("LIMIT_REACHED", await Browser.ErrorCodeAsync(sixth));

        // Um corpo com tenantId é ignorado: o domínio nasce no tenant do contexto.
        var forged = await ownerB.SendAsync(HttpMethod.Post, OwnDomains, new { hostname = Host(), tenantId = world.TenantA });
        Assert.Equal(HttpStatusCode.Created, forged.StatusCode);
        Assert.Equal(world.TenantB, await AuthHarness.ScalarAsync<Guid>(db, "SELECT tenant_id FROM tenant_domain WHERE id = @d", ("d", Guid.Parse((string)(await BodyAsync(forged))["id"]!))));
    }

    [Fact]
    public async Task Operador_verifica_o_pedido_do_owner_troca_o_primario_e_tenant_suspenso_da_STATE_INVALID()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);

        var (domainId, token) = await RegisterAsync(owner, OwnDomains, Host());
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{domainId}/verify", new { token, primary = true })).StatusCode);
        Assert.Equal("verified", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainId)));

        // Segundo verificado com primary=true troca o primário; o índice único de primário segue valendo.
        var (second, secondToken) = await RegisterAsync(owner, OwnDomains, Host());
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{second}/verify", new { token = secondToken, primary = true })).StatusCode);
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_domain WHERE tenant_id = @t AND is_primary", ("t", world.TenantA)));
        Assert.False(await AuthHarness.ScalarAsync<bool>(db, "SELECT is_primary FROM tenant_domain WHERE id = @d", ("d", domainId)));

        // Tenant suspenso: o operador não registra nem verifica (STATE_INVALID).
        var (pending, pendingToken) = await RegisterAsync(browser, $"{Platform}/tenants/{world.TenantB}/domains", Host());
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{world.TenantB}/suspend")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{pending}/verify", new { token = pendingToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{world.TenantB}/domains", new { hostname = Host() })).StatusCode);
    }

    [Fact]
    public async Task Mutacoes_de_ciclo_de_vida_passam_pelo_limite_por_usuario()
    {
        await using var factory = NewFactory(db, new AuthApiOptions { Extra = new Dictionary<string, string> { ["Auth:Mutations:PerUserPerMinute"] = "4" } });
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug = Slug(), displayName = "L" })).StatusCode);
        }

        var limited = await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants", new { slug = Slug(), displayName = "L" });
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.Equal("RATE_LIMITED", await Browser.ErrorCodeAsync(limited));
        Assert.Equal((HttpStatusCode)429, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/tenants/{Guid.NewGuid()}/suspend")).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await browser.SendAsync(HttpMethod.Post, $"{Platform}/domains/{Guid.NewGuid()}/remove")).StatusCode);
    }
}
