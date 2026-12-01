using System.Net;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.Tenants;
using static Catalog.IntegrationTests.Auth.IdentityHarness;

namespace Catalog.IntegrationTests.Auth;

/// <summary>S5a: reautenticação por senha para ação sensível (ADR a): mudar papel e remover membro exigem senha recente (5 min).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReauthTests(DatabaseFixture db)
{
    private static async Task<Browser> LoginOnlyAsync(AuthApiFactory factory, Person person)
    {
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(person.Email)).StatusCode);
        return browser;
    }

    [Fact]
    public async Task Mudar_papel_e_remover_membro_sem_reautenticacao_recente_devolvem_401_AUTH_REAUTH_REQUIRED_e_nada_muda()
    {
        await using var factory = new AuthApiFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var owner = await LoginOnlyAsync(factory, world.OwnerA);

        var role = await owner.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{world.EditorA.Id}/role", new { role = "owner" });
        var delete = await owner.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{world.EditorA.Id}");

        foreach (var response in new[] { role, delete })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(response));
            AssertPrivateNoStore(response);
        }

        Assert.Equal("editor", await TenantHarness.RoleInDbAsync(db, world.TenantA, world.EditorA.Id));
        Assert.Equal("active", await TenantHarness.StatusInDbAsync(db, world.TenantA, world.EditorA.Id));
        Assert.Equal(HttpStatusCode.OK, (await owner.MembersAsync()).StatusCode); // leitura não exige reautenticação
    }

    [Fact]
    public async Task Reautenticar_libera_por_5_minutos_senha_errada_nao_libera_e_o_claim_sobrevive_as_reemissoes_do_validador()
    {
        await using var factory = new AuthApiFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var owner = await LoginOnlyAsync(factory, world.OwnerA);

        var wrong = await owner.ReauthAsync("Wrong-Password-123");
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(wrong));
        Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(await owner.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{world.EditorA.Id}/role", new { role = "owner" })));

        Assert.Equal(HttpStatusCode.NoContent, (await owner.ReauthAsync()).StatusCode);
        factory.Time.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal(HttpStatusCode.OK, (await owner.SessionAsync()).StatusCode); // o validador do stamp reemite o ticket (>= 1 min): o claim precisa ir junto
        Assert.NotNull(await ClaimAsync(owner, "reauth_at_utc"));
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{world.EditorA.Id}/role", new { role = "owner" })).StatusCode);

        factory.Time.Advance(TimeSpan.FromSeconds(3 * 60 + 29)); // 4 min 59 s desde a reautenticação: ainda vale
        Assert.Equal(HttpStatusCode.OK, (await owner.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{world.EditorA.Id}/role", new { role = "editor" })).StatusCode);
        factory.Time.Advance(TimeSpan.FromSeconds(2)); // 5 min 1 s: venceu
        Assert.Equal("AUTH_REAUTH_REQUIRED", await Browser.ErrorCodeAsync(await owner.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{world.EditorA.Id}")));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.ReauthAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{world.EditorA.Id}")).StatusCode);
    }

    [Fact]
    public async Task Reautenticar_nao_concede_permissao_editor_segue_com_403_e_senha_errada_conta_no_lockout()
    {
        await using var factory = new AuthApiFactory(db);
        var world = await TenantHarness.CreateWorldAsync(factory, db);
        var editor = await LoginOnlyAsync(factory, world.EditorA);

        // A autorização roda ANTES do filtro de reautenticação: sem permissão é 403, com ou sem senha recente.
        Assert.Equal("TENANT_ACCESS_DENIED", await Browser.ErrorCodeAsync(await editor.SendAsync(HttpMethod.Put, $"/api/v1/tenant/members/{world.OwnerA.Id}/role", new { role = "editor" })));
        Assert.Equal(HttpStatusCode.NoContent, (await editor.ReauthAsync()).StatusCode);
        Assert.Equal("TENANT_ACCESS_DENIED", await Browser.ErrorCodeAsync(await editor.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{world.OwnerA.Id}")));
        Assert.Equal("owner", await TenantHarness.RoleInDbAsync(db, world.TenantA, world.OwnerA.Id));

        // Chutar a senha pela reautenticação conta no MESMO lockout do login (par identificador + IP).
        var ip = AuthHarness.NewIp();
        var thief = NewBrowser(factory, ip);
        Assert.Equal(HttpStatusCode.OK, (await thief.LoginAsync(world.OwnerB.Email)).StatusCode);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(await thief.ReauthAsync("Wrong-Password-123")));
        }

        var blocked = await thief.ReauthAsync(AuthHarness.Senha); // senha CERTA, mas o par está bloqueado
        Assert.Equal("AUTH_INVALID_CREDENTIALS", await Browser.ErrorCodeAsync(blocked));
    }
}
