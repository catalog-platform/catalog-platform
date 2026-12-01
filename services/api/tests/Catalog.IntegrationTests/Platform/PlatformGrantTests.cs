using System.Net;
using System.Text.Json.Nodes;
using Catalog.Application.Email;
using Catalog.Application.Platform;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.Tenants;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Catalog.IntegrationTests.Auth.IdentityHarness;
using static Catalog.IntegrationTests.Platform.PlatformHarness;

namespace Catalog.IntegrationTests.Platform;

/// <summary>Auditor que sempre falha: prova que a falha da auditoria NEGA o acesso (fail-closed).</summary>
public sealed class FailingAuditor : IOperatorAccessAuditor
{
    public Task<bool> RecordAsync(Guid tenantId, Guid operatorId, Guid grantId, string scope, string route, string? traceId, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

/// <summary>S5b: operador, grants e auditoria de plataforma (ADR-0003 b, T22).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PlatformGrantTests(DatabaseFixture db)
{
    private const string Members = "/api/v1/tenant/members";

    [Fact]
    public async Task Pedido_fica_requested_so_o_owner_aceita_e_o_operador_le_membros_com_auditoria_antes_do_dado()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var operatorBrowser = await LoginOperatorAsync(factory, op);
        var slug = await SlugAsync(db, world.TenantA);

        // Sem grant: o operador não alcança nada do tenant (nem tem tenant ativo).
        Assert.Equal(HttpStatusCode.NotFound, (await operatorBrowser.SendAsync(HttpMethod.Get, Members)).StatusCode);

        var requested = await RequestAsync(operatorBrowser, slug);
        Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
        AssertPrivateNoStore(requested);
        Assert.Equal("requested", (string)(await Browser.Json(requested))["status"]!);
        var grantId = await GrantIdAsync(requested);
        SettleClock(factory);
        Assert.Single(await MailAsync(factory, EmailKind.GrantRequested, world.OwnerA.Email)); // aviso ao owner

        // Pedido não vale: activate recusa com o 404 de sempre.
        Assert.Equal(HttpStatusCode.NotFound, (await operatorBrowser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);

        // O owner enxerga o pedido, aceita (reautenticado) e o aprovador gravado é ELE.
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var listed = await Browser.Json(await owner.SendAsync(HttpMethod.Get, "/api/v1/tenant/grants"));
        Assert.Contains(((JsonArray)listed["items"]!), i => (string)i!["id"]! == grantId.ToString() && (string)i["status"]! == "requested");
        var approved = await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/approve");
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(world.OwnerA.Id, await AuthHarness.ScalarAsync<Guid>(db, "SELECT approved_by_owner_id FROM platform_access_grant WHERE id = @g", ("g", grantId)));

        // Agora o operador ativa e lê. Cada leitura grava audit_log actor_kind='operator' ANTES de o dado sair.
        Assert.Equal(HttpStatusCode.OK, (await operatorBrowser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);
        Assert.Equal(0L, await AuditCountAsync(db, world.TenantA, "operator"));
        var read = await operatorBrowser.SendAsync(HttpMethod.Get, Members);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        AssertPrivateNoStore(read);
        Assert.Equal(1L, await AuditCountAsync(db, world.TenantA, "operator"));
        await operatorBrowser.SendAsync(HttpMethod.Get, Members);
        Assert.Equal(2L, await AuditCountAsync(db, world.TenantA, "operator"));
        Assert.Equal(op.Id, await AuthHarness.ScalarAsync<Guid>(db, "SELECT actor_user_id FROM audit_log WHERE tenant_id = @t AND actor_kind = 'operator' LIMIT 1", ("t", world.TenantA)));

        // Só leitura, nada de gestão: o papel sintético não tem members.manage nem grants.manage.
        var someone = world.EditorA.Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorBrowser.SendAsync(HttpMethod.Delete, $"{Members}/{someone}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorBrowser.SendAsync(HttpMethod.Put, $"{Members}/{someone}/role", new { role = "owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorBrowser.SendAsync(HttpMethod.Get, "/api/v1/tenant/grants")).StatusCode);
        Assert.Equal("editor", await TenantHarness.RoleInDbAsync(db, world.TenantA, someone));
    }

    [Fact]
    public async Task Operador_owner_em_A_sem_grant_em_B_recebe_404_e_ser_owner_nao_concede_nada_de_plataforma()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        await TenantHarness.AddMembershipAsync(db, world.TenantA, op.Id, "owner");
        var browser = await LoginOperatorAsync(factory, op);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode); // A: pela MEMBERSHIP

        // B: selecionar, ler e ativar com um pedido ainda não aceito: sempre 404.
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, "/api/v1/session/tenant", new { tenantId = world.TenantB })).StatusCode);
        var pending = await GrantIdAsync(await RequestAsync(browser, await SlugAsync(db, world.TenantB)));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{pending}/activate")).StatusCode);
        var forged = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await forged.SendAsync(HttpMethod.Get, $"/__test/grant-session/{op.Id}/{world.TenantB}/{pending}", withCsrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await forged.SendAsync(HttpMethod.Get, Members)).StatusCode); // ticket com grant_id de pedido: o middleware relê e nega
        Assert.Equal(0L, await AuditCountAsync(db, world.TenantB, "operator"));

        // O owner de A não aprova pedido de B (o tenant do contexto filtra) e um owner comum não tem nenhuma rota de plataforma.
        var ownerOfA = await TenantHarness.LoginAsync(factory, world.OwnerA);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerOfA.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{pending}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerOfA.SendAsync(HttpMethod.Post, "/api/v1/platform/grants", new GrantBody("x", "read", "y", 5, false))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerOfA.SendAsync(HttpMethod.Get, "/api/v1/platform/grants")).StatusCode);
    }

    [Fact]
    public async Task Emergencia_so_leitura_ate_60_min_vale_na_hora_avisa_o_owner_audita_e_expira()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var slug = await SlugAsync(db, world.TenantA);

        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(browser, slug, scope: "write", minutes: 30, emergency: true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(browser, slug, minutes: 61, emergency: true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(browser, slug, reason: "  ", emergency: true)).StatusCode);

        var response = await RequestAsync(browser, slug, minutes: 30, emergency: true);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var grantId = await GrantIdAsync(response);
        Assert.Equal("approved", (string)(await Browser.Json(response))["status"]!); // vale na hora, sem aceite
        Assert.Null(await AuthHarness.ScalarAsync<Guid?>(db, "SELECT approved_by_owner_id FROM platform_access_grant WHERE id = @g", ("g", grantId)));
        Assert.Single(await MailAsync(factory, EmailKind.GrantEmergency, world.OwnerA.Email));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_audit_log WHERE action = 'grant.emergency' AND actor_user_id = @u AND target_tenant_id = @t", ("u", op.Id), ("t", world.TenantA)));
        Assert.Contains("ALERTA", factory.Logs.Output, StringComparison.Ordinal); // alerta interno
        Assert.DoesNotContain(world.OwnerA.Email, factory.Logs.Output, StringComparison.OrdinalIgnoreCase);

        SettleClock(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);

        // A emergência expira em 30 min (aqui): o 2º fator recente é renovado a cada 10 min (a sessão ociosa de operador dura 15 min) e o 31º minuto nega, sem cache.
        foreach (var minutes in new[] { 10, 10, 11 })
        {
            factory.Time.Advance(TimeSpan.FromMinutes(minutes));
            NextStep(factory);
            var verify = await browser.SendAsync(HttpMethod.Post, "/api/v1/platform/mfa/verify", new CodeBody(CodeNow(factory, op.Secret)));
            Assert.True(verify.StatusCode == HttpStatusCode.NoContent, verify.StatusCode + " " + await verify.Content.ReadAsStringAsync());
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode); // vencido
    }

    [Fact]
    public async Task Write_sem_aceite_do_owner_nao_vale_pela_API_nem_pelo_banco()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var grantId = await GrantIdAsync(await RequestAsync(browser, await SlugAsync(db, world.TenantA), scope: "write"));
        SettleClock(factory);

        Assert.Equal("requested", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", grantId)));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);

        // O operador não aprova o próprio pedido: sem tenant no contexto a RLS esconde a linha (0 linhas) e nada muda.
        await using var app = db.AppSource(Route.PgBouncer);
        var changed = await Db.InTxAsync(app, new Catalog.Application.Persistence.TenantContext(null, op.Id), (c, tx) =>
            Db.ExecAsync(c, tx, "UPDATE platform_access_grant SET status = 'approved' WHERE id = @g", ("g", grantId)));
        Assert.Equal(0, changed);
        Assert.Equal("requested", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", grantId)));

        // Com aceite do owner, write vira approved e SÓ então vale (o CHECK do banco exige o aprovador).
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);
        Assert.Equal("write", await AuthHarness.ScalarAsync<string>(db, "SELECT scope FROM platform_access_grant WHERE id = @g", ("g", grantId)));
    }

    [Fact]
    public async Task Revogado_e_vencido_negam_na_PROXIMA_requisicao_sem_cache()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var slug = await SlugAsync(db, world.TenantA);

        var first = await GrantIdAsync(await RequestAsync(browser, slug, minutes: 5));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{first}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{first}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);

        // Revogado pelo owner: a requisição SEGUINTE já nega (nenhum tempo passou).
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{first}/revoke")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{first}/revoke")).StatusCode); // estado final

        // Vencido: passou a janela de 5 min.
        var second = await GrantIdAsync(await RequestAsync(browser, slug, minutes: 5));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{second}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{second}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);
        factory.Time.Advance(TimeSpan.FromMinutes(6));
        NextStep(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Post, "/api/v1/platform/mfa/verify", new CodeBody(CodeNow(factory, op.Secret)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);

        // Pedido vencido sem aceite não pode mais ser aprovado.
        var late = await GrantIdAsync(await RequestAsync(browser, slug, minutes: 5));
        SettleClock(factory);
        factory.Time.Advance(TimeSpan.FromMinutes(6));
        await owner.ReauthAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{late}/approve")).StatusCode);
    }

    [Fact]
    public async Task Acesso_por_grant_read_roda_em_transacao_READ_ONLY_mesmo_que_o_codigo_peca_escrita()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var grantId = await GrantIdAsync(await RequestAsync(browser, await SlugAsync(db, world.TenantA), emergency: true, minutes: 30));
        SettleClock(factory);
        await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate");

        var viaGrant = await Browser.Json(await browser.SendAsync(HttpMethod.Get, "/api/v1/tenant/__mode-probe"));
        Assert.Equal("on", (string)viaGrant["readOnly"]!); // o código pediu Write; o banco viu READ ONLY

        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);
        var viaMembership = await Browser.Json(await owner.SendAsync(HttpMethod.Get, "/api/v1/tenant/__mode-probe"));
        Assert.Equal("off", (string)viaMembership["readOnly"]!); // por membership a escrita segue valendo
    }

    [Fact]
    public async Task Falha_da_auditoria_nega_o_acesso_e_nenhum_dado_sai()
    {
        await using var factory = NewFactory(db, new AuthApiOptions
        {
            Services = services => services.AddScoped<FailSwitch>().Replace(ServiceDescriptor.Scoped<IOperatorAccessAuditor>(sp => sp.GetRequiredService<FailSwitch>().Failing ? new FailingAuditor() : ActivatorUtilities.CreateInstance<Catalog.Infrastructure.Platform.NpgsqlOperatorAccessAuditor>(sp))),
        });
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var grantId = await GrantIdAsync(await RequestAsync(browser, await SlugAsync(db, world.TenantA), emergency: true, minutes: 30));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);
        Assert.Equal(1L, await AuditCountAsync(db, world.TenantA, "operator"));

        FailSwitch.Global = true;
        try
        {
            var denied = await browser.SendAsync(HttpMethod.Get, Members);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
            var body = await denied.Content.ReadAsStringAsync();
            Assert.DoesNotContain("userId", body, StringComparison.Ordinal); // nenhum dado do tenant
            Assert.Equal(1L, await AuditCountAsync(db, world.TenantA, "operator"));
        }
        finally
        {
            FailSwitch.Global = false;
        }
    }

    public sealed class FailSwitch
    {
        public static bool Global { get; set; }

        public bool Failing => Global;
    }

    [Fact]
    public async Task Grant_de_outro_operador_ou_revogado_no_ticket_forjado_e_negado_e_so_approved_vale()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var other = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var otherBrowser = await LoginOperatorAsync(factory, other);
        var slug = await SlugAsync(db, world.TenantA);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);

        var mine = await GrantIdAsync(await RequestAsync(browser, slug, emergency: true, minutes: 30));
        SettleClock(factory);

        // Ticket de OUTRO operador apontando para o grant do primeiro: nega (o grant é lido com o usuário do ticket).
        var thief = NewBrowser(factory);
        await thief.SendAsync(HttpMethod.Get, $"/__test/grant-session/{other.Id}/{world.TenantA}/{mine}", withCsrf: false);
        Assert.Equal(HttpStatusCode.NotFound, (await thief.SendAsync(HttpMethod.Get, Members)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherBrowser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{mine}/activate")).StatusCode);

        // Ticket do dono do grant mas com o TENANT errado (B): nega.
        var wrongTenant = NewBrowser(factory);
        await wrongTenant.SendAsync(HttpMethod.Get, $"/__test/grant-session/{op.Id}/{world.TenantB}/{mine}", withCsrf: false);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongTenant.SendAsync(HttpMethod.Get, Members)).StatusCode);

        // O grant certo vale; revogado deixa de valer no MESMO ticket.
        var right = NewBrowser(factory);
        await right.SendAsync(HttpMethod.Get, $"/__test/grant-session/{op.Id}/{world.TenantA}/{mine}", withCsrf: false);
        Assert.Equal(HttpStatusCode.OK, (await right.SendAsync(HttpMethod.Get, Members)).StatusCode);
        await owner.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{mine}/revoke");
        Assert.Equal(HttpStatusCode.NotFound, (await right.SendAsync(HttpMethod.Get, Members)).StatusCode);
    }

    [Fact]
    public async Task Acao_de_plataforma_com_2o_fator_mais_antigo_que_10_min_devolve_401_AUTH_MFA_REQUIRED_ate_renovar()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var slug = await SlugAsync(db, world.TenantA);
        var grantId = await GrantIdAsync(await RequestAsync(browser, slug, emergency: true, minutes: 60));
        SettleClock(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{grantId}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);

        factory.Time.Advance(TimeSpan.FromMinutes(11)); // o ticket de operador ocioso de 15 min ainda vale; o 2º fator recente não
        foreach (var call in new Func<Task<HttpResponseMessage>>[]
        {
            () => RequestAsync(browser, slug),
            () => browser.SendAsync(HttpMethod.Get, "/api/v1/platform/grants"),
            () => browser.SendAsync(HttpMethod.Get, Members), // leitura de tenant sob grant também é ação de plataforma
        })
        {
            var response = await call();
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(response));
        }

        Assert.Equal(1L, await AuditCountAsync(db, world.TenantA, "operator")); // a leitura negada não gerou acesso nem auditoria

        // Código errado não renova (e conta no lockout do 2º fator); o certo renova.
        var wrong = await browser.SendAsync(HttpMethod.Post, "/api/v1/platform/mfa/verify", new CodeBody("000000"));
        Assert.Equal("MFA_CODE_INVALID", await Browser.ErrorCodeAsync(wrong));
        NextStep(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Post, "/api/v1/platform/mfa/verify", new CodeBody(CodeNow(factory, op.Secret)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(HttpMethod.Get, Members)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RequestAsync(browser, slug)).StatusCode);
    }

    [Fact]
    public async Task Operador_cancela_o_proprio_pedido_e_so_ele_e_so_enquanto_requested()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var other = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var otherBrowser = await LoginOperatorAsync(factory, other);
        var slug = await SlugAsync(db, world.TenantA);

        var pending = await GrantIdAsync(await RequestAsync(browser, slug));
        Assert.Equal(HttpStatusCode.NotFound, (await otherBrowser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{pending}/cancel")).StatusCode); // de outro
        Assert.Equal("requested", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", pending)));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{pending}/cancel")).StatusCode);
        Assert.Equal("revoked", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", pending)));
        Assert.Equal(1L, await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM platform_audit_log WHERE action = 'grant.cancelled' AND actor_user_id = @u", ("u", op.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{pending}/cancel")).StatusCode); // estado final

        var approved = await GrantIdAsync(await RequestAsync(browser, slug, emergency: true, minutes: 10));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{approved}/cancel")).StatusCode); // aprovado não se cancela (o owner revoga)
        Assert.Equal(HttpStatusCode.NotFound, (await browser.SendAsync(HttpMethod.Post, $"/api/v1/platform/grants/{Guid.NewGuid()}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Post, "/api/v1/platform/grants/x/cancel")).StatusCode);
    }

    [Fact]
    public async Task Owner_precisa_de_permissao_e_reautenticacao_e_editor_nao_gerencia_grants()
    {
        await using var factory = NewFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var op = await CreateOperatorAsync(factory);
        var browser = await LoginOperatorAsync(factory, op);
        var grantId = await GrantIdAsync(await RequestAsync(browser, await SlugAsync(db, world.TenantA)));
        SettleClock(factory);

        var editor = await TenantHarness.LoginAsync(factory, world.EditorA);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.SendAsync(HttpMethod.Get, "/api/v1/tenant/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/approve")).StatusCode);

        var ownerNoReauth = NewBrowser(factory);
        await ownerNoReauth.LoginAsync(world.OwnerA.Email);
        var denied = await ownerNoReauth.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/approve");
        Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(denied));
        Assert.Equal("requested", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", grantId)));

        // Owner de OUTRO tenant: 404 (o tenant do contexto filtra).
        var ownerB = await TenantHarness.LoginAsync(factory, world.OwnerB);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerB.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/approve")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerB.SendAsync(HttpMethod.Post, $"/api/v1/tenant/grants/{grantId}/revoke")).StatusCode);
        Assert.DoesNotContain(((JsonArray)(await Browser.Json(await ownerB.SendAsync(HttpMethod.Get, "/api/v1/tenant/grants")))["items"]!), i => (string)i!["id"]! == grantId.ToString());
    }

    [Fact]
    public async Task Mutacoes_administrativas_tem_limite_por_usuario_com_Retry_After()
    {
        await using var factory = NewFactory(db, new AuthApiOptions { Extra = new Dictionary<string, string> { ["Auth:Mutations:PerUserPerMinute"] = "3" } });
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var owner = await TenantHarness.LoginAsync(factory, world.OwnerA);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Put, $"{Members}/{world.EditorA.Id}/role", new { role = i % 2 == 0 ? "owner" : "editor" })).StatusCode);
        }

        var limited = await owner.SendAsync(HttpMethod.Put, $"{Members}/{world.EditorA.Id}/role", new { role = "editor" });
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.Equal("RATE_LIMITED", await Browser.ErrorCodeAsync(limited));
        Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture), 1, 60);
        Assert.Equal((HttpStatusCode)429, (await owner.SendAsync(HttpMethod.Post, "/api/v1/tenant/grants/" + Guid.NewGuid() + "/revoke")).StatusCode); // o mesmo balde (por usuário)

        factory.Time.Advance(TimeSpan.FromSeconds(61));
        await owner.ReauthAsync();
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Put, $"{Members}/{world.EditorA.Id}/role", new { role = "editor" })).StatusCode);
    }

    [Fact]
    public async Task Nenhuma_rota_cadastra_ou_promove_operador_e_os_DTOs_da_plataforma_nao_trazem_papel_nem_usuario()
    {
        await using var factory = NewFactory(db);
        var client = factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var schemas = document["components"]!["schemas"]!.AsObject();
        var forbidden = new[] { "role", "platformrole", "isoperator", "operator", "userid", "email", "tenantid", "approvedbyownerid" };

        foreach (var name in new[] { "GrantRequestBody", "MfaCodeBody" })
        {
            var properties = schemas[name]!["properties"]!.AsObject().Select(p => p.Key.ToLowerInvariant()).ToArray();
            Assert.Empty(properties.Intersect(forbidden));
        }

        // Nenhum caminho de escrita aceita "platformRole"/"operator" em corpo algum; promover é só pelo banco/CLI.
        var allBodies = schemas.SelectMany(s => s.Value!["properties"]?.AsObject().Select(p => (Schema: s.Key, Property: p.Key.ToLowerInvariant())) ?? []).ToArray();
        Assert.DoesNotContain(allBodies, p => p.Property is "platformrole" or "isoperator" && !p.Schema.Contains("Session", StringComparison.Ordinal));
        Assert.Empty(FindExamples(document));
        Assert.DoesNotContain(document["paths"]!.AsObject().Select(p => p.Key), p => p.Contains("promote", StringComparison.OrdinalIgnoreCase) || p.Contains("operators", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> FindExamples(JsonNode? node)
    {
        var found = new List<string>();
        void Walk(JsonNode? current, string path)
        {
            if (current is JsonObject obj)
            {
                foreach (var (key, value) in obj)
                {
                    if (key is "example" or "examples")
                    {
                        found.Add(path + "/" + key);
                    }

                    Walk(value, path + "/" + key);
                }
            }
            else if (current is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                {
                    Walk(array[i], path + "/" + i);
                }
            }
        }

        Walk(node, string.Empty);
        return found;
    }
}
