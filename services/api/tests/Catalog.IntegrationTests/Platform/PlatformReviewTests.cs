using System.Net;
using Catalog.Application.Email;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.Tenants;
using static Catalog.IntegrationTests.Auth.IdentityHarness;
using static Catalog.IntegrationTests.Platform.PlatformHarness;

namespace Catalog.IntegrationTests.Platform;

/// <summary>Revisão independente do PR #46: cooldown e teto de emergências, limite de mutações do operador e ativação por id.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PlatformReviewTests(DatabaseFixture db)
{
    private const string Emergency = "/api/v1/platform/grants";

    private static async Task<string> CodeAsync(HttpResponseMessage response) => await Browser.ErrorCodeAsync(response) ?? string.Empty;

    [Fact]
    public async Task Emergencia_revogada_pelo_owner_nao_pode_ser_pedida_de_novo_antes_do_cooldown_por_operador_e_tenant()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var other = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var otherBrowser = await LoginOperatorAsync(factory, other);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var slugA = await SlugAsync(db, world.TenantA);
        var slugB = await SlugAsync(db, world.TenantB);

        var first = await GrantIdAsync(await RequestAsync(browser, slugA, emergency: true, minutes: 30));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{first}/revoke")).StatusCode);
        var mailBefore = (await MailAsync(factory, EmailKind.GrantEmergency, world.OwnerA.Email)).Count;

        // Logo depois da revogação: o MESMO operador no MESMO tenant leva 429 e nada é criado nem avisado.
        var refused = await RequestAsync(browser, slugA, emergency: true, minutes: 30);
        Assert.Equal((HttpStatusCode)429, refused.StatusCode);
        Assert.Equal("RATE_LIMITED", await CodeAsync(refused));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_access_grant WHERE operator_user_id = @u AND tenant_id = @t", ("u", op.Id), ("t", world.TenantA)));
        Assert.Equal(mailBefore, (await MailAsync(factory, EmailKind.GrantEmergency, world.OwnerA.Email)).Count);

        // O cooldown é por (operador, tenant): outro tenant e outro operador seguem livres; pedido NORMAL não é afetado.
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugB, emergency: true, minutes: 10)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(otherBrowser, slugA, emergency: true, minutes: 10)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugA, minutes: 10)).StatusCode);

        // Passado o cooldown (padrão 60 min; o relógio do banco é o que vale), volta a poder.
        await AuthHarness.ExecAsync(db, "UPDATE platform_access_grant SET revoked_at = now() - interval '61 minutes' WHERE id = @g", ("g", first));
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugA, emergency: true, minutes: 10)).StatusCode);
    }

    [Fact]
    public async Task Teto_diario_de_emergencias_vale_por_operador_e_por_tenant_e_libera_apos_24_horas()
    {
        var extra = new Dictionary<string, string>
        {
            ["Auth:Platform:EmergencyPerOperatorPerDay"] = "2",
            ["Auth:Platform:EmergencyPerTenantPerDay"] = "3",
            ["Auth:Mutations:PerUserPerMinute"] = "500",
        };
        await using var factory = NewFactory(db, new AuthApiOptions { Extra = extra });
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var other = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var otherBrowser = await LoginOperatorAsync(factory, other);
        var slugA = await SlugAsync(db, world.TenantA);
        var slugB = await SlugAsync(db, world.TenantB);

        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugA, emergency: true, minutes: 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugA, emergency: true, minutes: 5)).StatusCode);

        // Teto POR OPERADOR (2): a 3ª, mesmo em outro tenant, é recusada.
        var byOperator = await RequestAsync(browser, slugB, emergency: true, minutes: 5);
        Assert.Equal((HttpStatusCode)429, byOperator.StatusCode);
        Assert.Equal("RATE_LIMITED", await CodeAsync(byOperator));

        // Teto POR TENANT (3): outro operador faz a 3ª no tenant A; a 4ª (de qualquer um) é recusada, o tenant B segue livre.
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(otherBrowser, slugA, emergency: true, minutes: 5)).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await RequestAsync(otherBrowser, slugA, emergency: true, minutes: 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(otherBrowser, slugB, emergency: true, minutes: 5)).StatusCode);
        Assert.Equal(3L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_access_grant WHERE tenant_id = @t AND emergency", ("t", world.TenantA)));

        // O pedido NORMAL não conta no teto de emergências.
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugA, minutes: 5)).StatusCode);

        // Passadas 24 h, os pedidos antigos saem da conta.
        await AuthHarness.ExecAsync(db, "UPDATE platform_access_grant SET created_at = now() - interval '25 hours' WHERE tenant_id = ANY(@t) AND emergency", ("t", new[] { world.TenantA, world.TenantB }));
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slugB, emergency: true, minutes: 5)).StatusCode);
    }

    private static readonly Dictionary<string, string> NoMutationLimit = new() { ["Auth:Mutations:PerUserPerMinute"] = "500" };

    [Fact]
    public async Task Rajada_paralela_de_15_emergencias_de_um_operador_cria_exatamente_3_e_recusa_12_com_429()
    {
        await using var factory = NewFactory(db, new AuthApiOptions { Extra = NoMutationLimit });
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var slug = await SlugAsync(db, world.TenantA);

        var responses = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => Task.Run(() => RequestAsync(browser, slug, emergency: true, minutes: 5))));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(12, responses.Count(r => (int)r.StatusCode == 429));
        Assert.Equal(3L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_access_grant WHERE operator_user_id = @u AND emergency", ("u", op.Id)));
    }

    [Fact]
    public async Task Rajada_paralela_de_operadores_no_mesmo_tenant_cria_exatamente_5_pelo_teto_do_tenant()
    {
        await using var factory = NewFactory(db, new AuthApiOptions { Extra = NoMutationLimit });
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var slug = await SlugAsync(db, world.TenantA);
        var browsers = new List<Browser>();
        for (var i = 0; i < 8; i++)
        {
            browsers.Add(await LoginOperatorAsync(factory, await CreateOperatorAsync(factory)));
        }

        var responses = await Task.WhenAll(browsers.SelectMany(b => Enumerable.Range(0, 3).Select(_ => Task.Run(() => RequestAsync(b, slug, emergency: true, minutes: 5)))));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(19, responses.Count(r => (int)r.StatusCode == 429)); // 8 operadores x 3 = 24 pedidos
        Assert.Equal(5L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_access_grant WHERE tenant_id = @t AND emergency", ("t", world.TenantA)));
    }

    [Fact]
    public async Task Mutacoes_do_operador_e_do_owner_nas_rotas_de_grant_passam_pelo_limite_por_usuario_61a_devolve_429()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var slug = await SlugAsync(db, world.TenantA);

        // 60 mutações do operador espalhadas em activate, cancel e pedido (todas legítimas ou 404; o limite conta antes da regra).
        for (var i = 0; i < 60; i++)
        {
            var response = (i % 3) switch
            {
                0 => await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{Guid.NewGuid()}/activate"),
                1 => await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{Guid.NewGuid()}/cancel"),
                _ => await RequestAsync(browser, slug, minutes: 5),
            };
            Assert.NotEqual((HttpStatusCode)429, response.StatusCode);
        }

        foreach (var response in new[]
        {
            await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{Guid.NewGuid()}/activate"),
            await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{Guid.NewGuid()}/cancel"),
            await RequestAsync(browser, slug, minutes: 5),
        })
        {
            Assert.Equal((HttpStatusCode)429, response.StatusCode);
            Assert.Equal("RATE_LIMITED", await CodeAsync(response));
        }

        // Owner: approve e revoke dividem o mesmo balde de 60.
        for (var i = 0; i < 60; i++)
        {
            var path = $"/api/v1/tenant/grants/{Guid.NewGuid()}/{(i % 2 == 0 ? "approve" : "revoke")}";
            Assert.NotEqual((HttpStatusCode)429, (await owner.SendAsync(HttpMethod.Post, path)).StatusCode);
        }

        Assert.Equal((HttpStatusCode)429, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{Guid.NewGuid()}/approve")).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{Guid.NewGuid()}/revoke")).StatusCode);
    }

    [Fact]
    public async Task Ativar_grant_antigo_com_mais_de_100_grants_do_operador_acha_o_grant_por_id_e_nao_devolve_500()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var slug = await SlugAsync(db, world.TenantA);

        var oldest = await GrantIdAsync(await RequestAsync(browser, slug, emergency: true, minutes: 30));
        SettleClock(factory);

        // 120 grants MAIS NOVOS empurram o primeiro para fora das 100 linhas da listagem.
        await AuthHarness.ExecAsync(
            db,
            """
            INSERT INTO platform_access_grant (tenant_id, operator_user_id, reason, scope, status, emergency, starts_at, expires_at, revoked_at, created_at)
            SELECT @t, @u, 'volume', 'read', 'revoked', false, now() - interval '2 hours', now() - interval '1 hour', now() - interval '1 hour',
                   now() + (i || ' seconds')::interval
              FROM generate_series(1, 120) AS i
            """,
            ("t", world.TenantA), ("u", op.Id));

        var listed = (System.Text.Json.Nodes.JsonArray)(await Browser.Json(await browser.SendAsync(HttpMethod.Get, Emergency)))["items"]!;
        Assert.Equal(100, listed.Count);
        Assert.DoesNotContain(listed, i => (string)i!["id"]! == oldest.ToString()); // a premissa do teste: ele não está na lista

        var activated = await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{oldest}/activate");
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        Assert.Equal(oldest.ToString(), (string)(await Browser.Json(activated))["id"]!);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, "/api/v1/tenant/members")).StatusCode);
    }
}
