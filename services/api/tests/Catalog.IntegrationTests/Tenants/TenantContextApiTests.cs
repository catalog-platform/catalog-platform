using System.Net;
using System.Text.Json.Nodes;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Catalog.IntegrationTests.Tenants.TenantHarness;

namespace Catalog.IntegrationTests.Tenants;

/// <summary>F2-01 S4: contexto de tenant, seleção de tenant e isolamento A x B pela rota real (T4, T5, T11).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantContextApiTests(DatabaseFixture db)
{
    private static string[] CacheControl(HttpResponseMessage response) =>
        response.Headers.NonValidated.Contains("Cache-Control") ? [.. response.Headers.NonValidated["Cache-Control"]] : [];

    // ---- usuário em A não lê nem altera nada de B por id, lista, paginação ou busca
    [Fact]
    public async Task Usuario_em_A_nao_le_nem_altera_nada_de_B_por_id_lista_paginacao_ou_busca()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);
        var expectedA = new[] { w.OwnerA.Id, w.EditorA.Id }.Order().ToList();

        // lista
        Assert.Equal(expectedA, (await IdsAsync(await ownerA.MembersAsync())).Order().ToList());

        // paginação por cursor, página de 1: percorre tudo e nunca sai de A
        var seen = new List<Guid>();
        string? cursor = null;
        for (var page = 0; page < 5; page++)
        {
            var response = await ownerA.MembersAsync("?limit=1" + (cursor is null ? "" : $"&after={cursor}"));
            var json = await Browser.Json(response);
            seen.AddRange(((JsonArray)json["items"]!).Select(i => Guid.Parse((string)i!["userId"]!)));
            cursor = (string?)json["nextCursor"];
            if (cursor is null)
            {
                break;
            }
        }

        Assert.Equal(expectedA, seen.Order().ToList());
        Assert.Null(cursor);

        // busca (filtros por papel e estado) com valores que existem em B
        Assert.Equal([w.EditorA.Id], await IdsAsync(await ownerA.MembersAsync("?role=editor")));
        Assert.Equal([w.OwnerA.Id], await IdsAsync(await ownerA.MembersAsync("?role=owner&status=active")));
        Assert.Empty(await IdsAsync(await ownerA.MembersAsync("?status=disabled")));
        // cursor apontando para um id de B não abre nada de B
        Assert.DoesNotContain(w.OwnerB.Id, await IdsAsync(await ownerA.MembersAsync($"?after={w.OwnerB.Id}")));

        // id: leitura, desativação e mudança de papel de membro de B (e de editor de B)
        foreach (var victim in new[] { w.OwnerB, w.EditorB })
        {
            var get = await ownerA.MemberAsync(victim.Id);
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            Assert.Equal("TENANT_NOT_FOUND", await Browser.ErrorCodeAsync(get));
            var delete = await ownerA.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{victim.Id}");
            Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
            var role = await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{victim.Id}/role", new { role = "owner" });
            Assert.Equal(HttpStatusCode.NotFound, role.StatusCode);
        }

        // nada mudou em B
        Assert.Equal("active", await StatusInDbAsync(db, w.TenantB, w.OwnerB.Id));
        Assert.Equal("active", await StatusInDbAsync(db, w.TenantB, w.EditorB.Id));
        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantB, w.EditorB.Id));
    }

    // ---- 404 idêntico: userId de B (sessão de A) x id inexistente
    [Fact]
    public async Task Members_userId_de_B_com_sessao_de_A_devolve_404_identico_ao_inexistente_em_corpo_cabecalhos_e_consultas()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);
        Assert.Equal(HttpStatusCode.OK, (await ownerA.MembersAsync()).StatusCode); // aquece o cache de membership: a comparação é do caminho do recurso
        await DbWait.QuiesceAsync(db);

        var inexistente = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var fingerprints = new List<string>();
        var deltas = new List<long>();
        foreach (var id in new[] { w.OwnerB.Id, inexistente, w.EditorB.Id, Guid.NewGuid(), inexistente, w.OwnerB.Id })
        {
            var before = await db.AppStatementCountAsync();
            var response = await ownerA.MemberAsync(id);
            var after = await db.AppStatementCountAsync();
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            fingerprints.Add(await Http.FingerprintAsync(response));
            deltas.Add(after - before);
        }

        Assert.All(fingerprints, f => Assert.Equal(fingerprints[0], f)); // status, corpo (sem traceId), Content-Type e demais cabeçalhos
        Assert.True(deltas[0] > 0, "a medição precisa enxergar as consultas (não vacuoso)");
        Assert.All(deltas, d => Assert.Equal(deltas[0], d)); // mesmo caminho: mesmo número de consultas no servidor (pg_stat_statements)
        Assert.Contains("TENANT_NOT_FOUND", fingerprints[0], StringComparison.Ordinal);
    }

    // ---- T5
    [Fact]
    public async Task TenantId_no_corpo_query_rota_ou_cabecalho_X_Tenant_Id_e_ignorado()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);
        var expectedA = new[] { w.OwnerA.Id, w.EditorA.Id }.Order().ToList();

        foreach (var spoof in new[] { w.TenantB.ToString(), w.TenantA.ToString(), Guid.NewGuid().ToString() })
        {
            // query
            Assert.Equal(expectedA, (await IdsAsync(await ownerA.MembersAsync($"?tenantId={spoof}&tenant_id={spoof}"))).Order().ToList());
            // cabeçalho (vários nomes plausíveis)
            var withHeaders = await ownerA.SendAsync(HttpMethod.Get, "/api/v1/tenant/members", tweak: r =>
            {
                r.Headers.TryAddWithoutValidation("X-Tenant-Id", spoof);
                r.Headers.TryAddWithoutValidation("X-Tenant", spoof);
                r.Headers.TryAddWithoutValidation("Tenant-Id", spoof);
            });
            Assert.Equal(expectedA, (await IdsAsync(withHeaders)).Order().ToList());
        }

        // rota: /api/v1/tenant/{id}/members não existe (o tenant nunca é segmento de rota)
        var routed = await ownerA.SendAsync(HttpMethod.Get, $"/api/v1/tenant/{w.TenantB}/members");
        Assert.Equal(HttpStatusCode.NotFound, routed.StatusCode);

        // corpo: tenantId extra no PUT de papel não muda o escopo (a mudança vale só em A)
        var changed = await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { role = "owner", tenantId = w.TenantB });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("owner", await RoleInDbAsync(db, w.TenantA, w.EditorA.Id));
        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantB, w.EditorB.Id));
        // e o PUT com tenantId de B para um usuário de B continua 404 (o escopo é A)
        var cross = await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorB.Id}/role", new { role = "owner", tenantId = w.TenantB });
        Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantB, w.EditorB.Id));
    }

    // ---- seleção de tenant
    [Fact]
    public async Task Selecionar_tenant_sem_membership_devolve_404_igual_ao_inexistente()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);

        var fingerprints = new List<string>();
        foreach (var tenant in new[] { w.TenantB, Guid.NewGuid(), Guid.Empty, w.TenantB })
        {
            var response = await ownerA.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = tenant });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("TENANT_NOT_FOUND", await Browser.ErrorCodeAsync(response));
            fingerprints.Add(await Http.FingerprintAsync(response));
        }

        Assert.All(fingerprints, f => Assert.Equal(fingerprints[0], f));

        // nada mudou: a sessão segue em A
        Assert.Equal(w.TenantA, Guid.Parse((string)(await Browser.Json(await ownerA.SessionAsync()))["activeTenantId"]!));
        // corpo ausente ou sem tenantId: 400 de validação (não é oráculo, é formato)
        var empty = await ownerA.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        // membership desativada = sem membership
        await AuthHarness.ExecAsync(db, "UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @t AND user_id = @u", ("t", w.TenantB), ("u", w.OwnerB.Id));
        var ownerB = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await ownerB.LoginAsync(w.OwnerB.Email)).StatusCode);
        var disabled = await ownerB.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantB });
        Assert.Equal(fingerprints[0], await Http.FingerprintAsync(disabled));
    }

    [Fact]
    public async Task Com_varias_memberships_o_tenant_ativo_so_existe_depois_de_escolher_e_a_expiracao_absoluta_nao_reinicia()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var multi = await CreatePersonAsync(factory);
        await AddMembershipAsync(db, w.TenantA, multi.Id, "editor");
        await AddMembershipAsync(db, w.TenantB, multi.Id, "owner");
        var browser = await LoginAsync(factory, multi);

        // sem escolha: sem tenant ativo = 404 (igual ao inexistente), e a lista mostra só as PRÓPRIAS memberships
        var session = await Browser.Json(await browser.SessionAsync());
        Assert.Null((string?)session["activeTenantId"]);
        var before = (long)session["authStartUtc"]!.GetValue<DateTimeOffset>().ToUnixTimeSeconds();
        var noTenant = await browser.MembersAsync();
        Assert.Equal(HttpStatusCode.NotFound, noTenant.StatusCode);
        Assert.Equal("TENANT_NOT_FOUND", await Browser.ErrorCodeAsync(noTenant));
        var tenants = (JsonArray)(await Browser.Json(await browser.SendAsync(HttpMethod.Get, "/api/v1/session/tenants")))["items"]!;
        Assert.Equal(new[] { w.TenantA, w.TenantB }.Order(), tenants.Select(t => Guid.Parse((string)t!["tenantId"]!)).Order());

        // escolhe A: 200, cookie reemitido, e só A aparece
        factory.Time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ReauthAsync()).StatusCode); // mudar papel e remover membro exigem senha recente (S5a)
        var selectA = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantA });
        Assert.Equal(HttpStatusCode.OK, selectA.StatusCode);
        Assert.Contains(browser.LastSetCookies, c => c.StartsWith("__Host-cat.sid=", StringComparison.Ordinal));
        Assert.Equal(new[] { w.OwnerA.Id, w.EditorA.Id, multi.Id }.Order(), (await IdsAsync(await browser.MembersAsync())).Order());
        var after = await Browser.Json(await browser.SessionAsync());
        Assert.Equal(w.TenantA, Guid.Parse((string)after["activeTenantId"]!));
        Assert.Equal(before, after["authStartUtc"]!.GetValue<DateTimeOffset>().ToUnixTimeSeconds()); // limite absoluto não reinicia

        // o papel vem da membership do tenant ATIVO: editor em A (sem gestão), owner em B
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.EditorA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantB })).StatusCode);
        Assert.Equal(new[] { w.OwnerB.Id, w.EditorB.Id, multi.Id }.Order(), (await IdsAsync(await browser.MembersAsync())).Order());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.EditorB.Id}")).StatusCode);

        // o validador do stamp reemite o ticket (1 min) várias vezes: o claim active_tenant sobrevive
        for (var i = 0; i < 4; i++)
        {
            factory.Time.Advance(TimeSpan.FromMinutes(2));
            var current = await Browser.Json(await browser.SessionAsync());
            Assert.Equal(w.TenantB, Guid.Parse((string)current["activeTenantId"]!));
        }
    }

    [Fact]
    public async Task Login_com_uma_membership_ativa_seleciona_o_tenant_e_sem_membership_nao_ha_tenant()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var orphan = await CreatePersonAsync(factory);
        var ownerA = await LoginAsync(factory, w.OwnerA);
        var lonely = await LoginAsync(factory, orphan);

        Assert.Equal(w.TenantA, Guid.Parse((string)(await Browser.Json(await ownerA.SessionAsync()))["activeTenantId"]!));
        Assert.Null((string?)(await Browser.Json(await lonely.SessionAsync()))["activeTenantId"]);
        Assert.Equal(HttpStatusCode.NotFound, (await lonely.MembersAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewBrowser(factory).MembersAsync()).StatusCode); // anônimo: 401, não 404
    }

    // ---- RBAC na aplicação: o banco NÃO barra (emenda S1 item 9)
    [Fact]
    public async Task Editor_chamando_gestao_de_membros_recebe_403_TENANT_ACCESS_DENIED_e_nada_muda()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var editor = await LoginAsync(factory, w.EditorA);

        // leitura de membros é permitida ao editor (permissão members.read)
        Assert.Equal(HttpStatusCode.OK, (await editor.MembersAsync()).StatusCode);

        var attempts = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Delete, $"/api/v1/tenant/members/{w.OwnerA.Id}", null),
            (HttpMethod.Delete, $"/api/v1/tenant/members/{w.EditorA.Id}", null),
            (HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { role = "owner" }), // editor tenta virar owner
            (HttpMethod.Put, $"/api/v1/tenant/members/{w.OwnerA.Id}/role", new { role = "editor" }),
        };
        foreach (var (method, path, body) in attempts)
        {
            var response = await editor.SendAsync(method, path, body);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("TENANT_ACCESS_DENIED", await Browser.ErrorCodeAsync(response));
        }

        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantA, w.EditorA.Id));
        Assert.Equal("owner", await RoleInDbAsync(db, w.TenantA, w.OwnerA.Id));
        Assert.Equal("active", await StatusInDbAsync(db, w.TenantA, w.OwnerA.Id));
    }

    [Fact]
    public async Task Owner_gerencia_membros_papel_invalido_e_400_e_remocao_e_idempotente()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);

        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { role = "superuser" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.SendAsync(HttpMethod.Get, "/api/v1/tenant/members/nao-e-guid")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.MembersAsync("?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.MembersAsync("?limit=201")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerA.MembersAsync("?role=root")).StatusCode);

        var promoted = await ownerA.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { role = "owner" });
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal("owner", (string?)(await Browser.Json(promoted))["role"]);

        Assert.Equal(HttpStatusCode.NoContent, (await ownerA.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.EditorA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ownerA.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.EditorA.Id}")).StatusCode);
        Assert.Equal("disabled", await StatusInDbAsync(db, w.TenantA, w.EditorA.Id));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM audit_log WHERE tenant_id = @t AND action = 'member.deactivated'", ("t", w.TenantA)));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM audit_log WHERE tenant_id = @t AND action = 'member.role_changed'", ("t", w.TenantA)));
    }

    // ---- O DTO de membro não expõe e-mail, hash nem dado de outro tenant
    [Fact]
    public async Task Dto_de_membro_nao_expoe_email_hash_nem_dados_de_outros_tenants()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);

        var list = await (await ownerA.MembersAsync()).Content.ReadAsStringAsync();
        var one = await (await ownerA.MemberAsync(w.EditorA.Id)).Content.ReadAsStringAsync();
        foreach (var body in new[] { list, one })
        {
            Assert.DoesNotContain("@", body, StringComparison.Ordinal);
            Assert.DoesNotContain(w.EditorA.Email, body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("stamp", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(w.TenantB.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(w.OwnerB.Id.ToString(), body, StringComparison.OrdinalIgnoreCase);
        }

        var keys = ((JsonObject)JsonNode.Parse(one)!).Select(p => p.Key).Order().ToArray();
        Assert.Equal(new[] { "isSelf", "joinedAt", "role", "status", "userId" }, keys);
    }

    // ---- Cache-Control private, no-store
    [Fact]
    public async Task Respostas_autenticadas_de_tenant_e_sessao_trazem_Cache_Control_private_no_store_em_todos_os_status()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);
        var editor = await LoginAsync(factory, w.EditorA);
        var anonymous = NewBrowser(factory);

        var responses = new Dictionary<string, HttpResponseMessage>
        {
            ["200 lista"] = await ownerA.MembersAsync(),
            ["200 um"] = await ownerA.MemberAsync(w.EditorA.Id),
            ["404 outro tenant"] = await ownerA.MemberAsync(w.OwnerB.Id),
            ["400"] = await ownerA.MembersAsync("?limit=0"),
            ["403"] = await editor.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.OwnerA.Id}"),
            ["401 anônimo"] = await anonymous.MembersAsync(),
            ["200 sessão"] = await ownerA.SessionAsync(),
            ["200 tenants"] = await ownerA.SendAsync(HttpMethod.Get, "/api/v1/session/tenants"),
            ["404 seleção"] = await ownerA.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantB }),
        };
        foreach (var (name, response) in responses)
        {
            Assert.True(CacheControl(response).SequenceEqual(["private, no-store"]), $"{name}: Cache-Control = [{string.Join(" ; ", CacheControl(response))}]");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, responses["401 anônimo"].StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, responses["403"].StatusCode);
    }

    // ---- chave de serviço x cookie
    [Fact]
    public async Task Chave_de_servico_nao_autoriza_a_rota_real_de_tenant_e_cookie_de_sessao_nao_autoriza_a_rota_publica()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var key = await PublicDb.CreateServiceClientAsync(db);
        var host = $"{PublicDb.Unique("loja")}.example.test";
        await AuthHarness.ExecAsync(db, "INSERT INTO tenant_domain (tenant_id, hostname, status, is_primary, verified_at) VALUES (@t, @h, 'verified', true, now())", ("t", w.TenantA), ("h", host));
        var anonymous = NewBrowser(factory);

        foreach (var path in new[] { "/api/v1/tenant/members", $"/api/v1/tenant/members/{w.OwnerA.Id}" })
        {
            var response = await anonymous.SendAsync(HttpMethod.Get, path, tweak: r =>
            {
                r.Headers.TryAddWithoutValidation("X-Service-Key", key);
                r.Headers.TryAddWithoutValidation("X-Catalog-Host", host);
            });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("AUTH_SESSION_EXPIRED", await Browser.ErrorCodeAsync(response));
        }

        foreach (var method in new[] { HttpMethod.Delete, HttpMethod.Put })
        {
            var mutation = await anonymous.SendAsync(method, $"/api/v1/tenant/members/{w.EditorA.Id}" + (method == HttpMethod.Put ? "/role" : ""), method == HttpMethod.Put ? new { role = "owner" } : null, withCsrf: false, tweak: r =>
            {
                r.Headers.TryAddWithoutValidation("X-Service-Key", key);
                r.Headers.TryAddWithoutValidation("X-Catalog-Host", host);
            });
            Assert.NotEqual(HttpStatusCode.OK, mutation.StatusCode);
            Assert.NotEqual(HttpStatusCode.NoContent, mutation.StatusCode);
        }

        Assert.Equal("active", await StatusInDbAsync(db, w.TenantA, w.EditorA.Id));
        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantA, w.EditorA.Id));

        // cookie de sessão válido, sem chave de serviço: a rota pública não o aceita
        var ownerA = await LoginAsync(factory, w.OwnerA);
        Assert.Equal(HttpStatusCode.OK, (await ownerA.MembersAsync()).StatusCode);
        var publicWithCookie = await Http.SiteAsync(ownerA.Http, null, host, r => r.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", ownerA.Cookies.Select(c => $"{c.Key}={c.Value}"))));
        Assert.Equal(HttpStatusCode.Unauthorized, publicWithCookie.StatusCode);
        Assert.Equal("SERVICE_KEY_INVALID", await Browser.ErrorCodeAsync(publicWithCookie));
    }

    // ---- PlatformOperator fora do escopo de tenant
    [Fact]
    public async Task Operador_com_tenant_ativo_owner_em_A_nao_ganha_acesso_a_B_e_sem_membership_nao_entra_em_nenhum()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var operatorEmail = AuthHarness.NewEmail();
        var operatorId = await AuthHarness.CreateUserAsync(factory, operatorEmail, isOperator: true);
        await AddMembershipAsync(db, w.TenantA, operatorId, "owner");
        var op = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await op.SendAsync(HttpMethod.Get, $"/__test/operator-session/{operatorId}", withCsrf: false)).StatusCode);
        await op.FetchCsrfAsync();

        // operador é owner em A: o acesso a A vem da MEMBERSHIP, não do papel de plataforma
        Assert.Equal(HttpStatusCode.OK, (await op.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantA })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.MembersAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await op.ReauthAsync()).StatusCode); // a escrita em B só chega ao 404 com senha recente (S5a)

        // B: seleção, leitura e escrita dão 404, idêntico ao inexistente
        var selectB = await op.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantB });
        var selectNone = await op.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, selectB.StatusCode);
        Assert.Equal(await Http.FingerprintAsync(selectNone), await Http.FingerprintAsync(selectB));
        var readB = await op.MemberAsync(w.OwnerB.Id);
        var readNone = await op.MemberAsync(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, readB.StatusCode);
        Assert.Equal(await Http.FingerprintAsync(readNone), await Http.FingerprintAsync(readB));
        Assert.Equal(HttpStatusCode.NotFound, (await op.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.OwnerB.Id}")).StatusCode);
        Assert.Equal("active", await StatusInDbAsync(db, w.TenantB, w.OwnerB.Id));

        // operador sem membership nenhuma não seleciona nem A
        var loneOperatorId = await AuthHarness.CreateUserAsync(factory, AuthHarness.NewEmail(), isOperator: true);
        var lone = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await lone.SendAsync(HttpMethod.Get, $"/__test/operator-session/{loneOperatorId}", withCsrf: false)).StatusCode);
        await lone.FetchCsrfAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await lone.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = w.TenantA })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lone.MembersAsync()).StatusCode);
    }

    // ---- ITenantUnitOfWork ligado ao contexto autenticado
    [Fact]
    public async Task UnitOfWork_ligado_ao_contexto_grava_o_set_config_do_tenant_autenticado_e_sem_contexto_falha()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<Catalog.Application.Persistence.ITenantUnitOfWork>();
            await Assert.ThrowsAsync<Catalog.Infrastructure.Persistence.TenantContextRequiredException>(() =>
                uow.ExecuteAsync(Catalog.Application.Persistence.AccessMode.Read, _ => Task.FromResult(0), CancellationToken.None));
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<Catalog.Application.Tenants.ITenantContextAccessor>()
                .Assign(new Catalog.Application.Tenants.AuthenticatedTenant(w.TenantA, w.OwnerA.Id, "owner"));
            var uow = scope.ServiceProvider.GetRequiredService<Catalog.Application.Persistence.ITenantUnitOfWork>();
            var db1 = scope.ServiceProvider.GetRequiredService<Catalog.Infrastructure.Persistence.TenantDbContext>();
            var seen = await uow.ExecuteAsync(
                Catalog.Application.Persistence.AccessMode.Read,
                async ct => await db1.Database
                    .SqlQueryRaw<string>("SELECT current_setting('app.tenant_id') || '|' || current_setting('app.user_id') || '|' || current_setting('app.access_mode') || '|' || current_setting('transaction_read_only') AS \"Value\"")
                    .ToListAsync(ct),
                CancellationToken.None);
            Assert.Equal([$"{w.TenantA}|{w.OwnerA.Id}|read|on"], seen);
        }
    }

    // ---- I3: o papel NUNCA vem do claim
    [Fact]
    public async Task Ticket_com_claims_de_papel_forjados_nao_da_permissao_o_papel_vem_da_membership()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, $"/__test/forged-session/{w.EditorA.Id}/{w.TenantA}", withCsrf: false)).StatusCode);
        await browser.FetchCsrfAsync();

        Assert.Equal(HttpStatusCode.OK, (await browser.MembersAsync()).StatusCode); // o ticket forjado vale como sessao do editor (read)
        var remove = await browser.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{w.OwnerA.Id}");
        var promote = await browser.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{w.EditorA.Id}/role", new { role = "owner" });
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
        Assert.Equal("TENANT_ACCESS_DENIED", await Browser.ErrorCodeAsync(remove));
        Assert.Equal(HttpStatusCode.Forbidden, promote.StatusCode);
        Assert.Equal("editor", await RoleInDbAsync(db, w.TenantA, w.EditorA.Id));
        Assert.Equal("active", await StatusInDbAsync(db, w.TenantA, w.OwnerA.Id));
    }

    // ---- S4: tenantId/userId nos logs (ids opacos), sem e-mail
    [Fact]
    public async Task Logs_da_requisicao_de_tenant_trazem_tenantId_e_userId_e_nunca_o_email()
    {
        await using var factory = new AuthApiFactory(db);
        var w = await CreateWorldAsync(factory, db);
        var ownerA = await LoginAsync(factory, w.OwnerA);

        Assert.Equal(HttpStatusCode.OK, (await ownerA.MembersAsync()).StatusCode);

        var lines = factory.Logs.Output.Split(Environment.NewLine).Where(l => l.Contains("/api/v1/tenant/members", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lines);
        Assert.Contains(lines, l => l.Contains(w.TenantA.ToString(), StringComparison.OrdinalIgnoreCase) && l.Contains(w.OwnerA.Id.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(w.OwnerA.Email, factory.Logs.Output, StringComparison.OrdinalIgnoreCase);
    }
}
