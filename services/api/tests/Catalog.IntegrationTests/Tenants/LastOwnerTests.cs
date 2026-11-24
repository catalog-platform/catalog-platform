using System.Net;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Npgsql;
using static Catalog.IntegrationTests.Tenants.TenantHarness;

namespace Catalog.IntegrationTests.Tenants;

/// <summary>Invariante do último owner (<c>LAST_OWNER_REQUIRED</c>), inclusive sob concorrência: o banco não a impõe, a aplicação sim.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class LastOwnerTests(DatabaseFixture db)
{
    private static string Delete(Guid user) => $"/api/v1/tenant/members/{user}";

    private static string Role(Guid user) => $"/api/v1/tenant/members/{user}/role";

    [Fact]
    public async Task Unico_owner_nao_sai_nem_e_rebaixado_e_com_dois_um_pode_sair()
    {
        await using var factory = new AuthApiFactory(db);
        var tenant = await CreateTenantAsync(db);
        var o1 = await CreateMemberAsync(factory, db, tenant, "owner");
        var editor = await CreateMemberAsync(factory, db, tenant, "editor");
        var b1 = await LoginAsync(factory, o1);

        var remove = await b1.SendAsync(HttpMethod.Delete, Delete(o1.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, remove.StatusCode);
        Assert.Equal("LAST_OWNER_REQUIRED", await Browser.ErrorCodeAsync(remove));
        var demote = await b1.SendAsync(HttpMethod.Put, Role(o1.Id), new { role = "editor" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, demote.StatusCode);
        Assert.Equal("LAST_OWNER_REQUIRED", await Browser.ErrorCodeAsync(demote));
        Assert.Equal(1L, await ActiveOwnersAsync(db, tenant));

        // promove o editor: agora o primeiro pode se rebaixar; o segundo, sozinho, não
        Assert.Equal(HttpStatusCode.OK, (await b1.SendAsync(HttpMethod.Put, Role(editor.Id), new { role = "owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b1.SendAsync(HttpMethod.Put, Role(o1.Id), new { role = "editor" })).StatusCode);
        Assert.Equal(1L, await ActiveOwnersAsync(db, tenant));
        var b2 = await LoginAsync(factory, editor);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await b2.SendAsync(HttpMethod.Delete, Delete(editor.Id))).StatusCode);
        Assert.Equal(1L, await ActiveOwnersAsync(db, tenant));

        // o antigo owner (agora editor) não gerencia mais nada
        Assert.Equal(HttpStatusCode.Forbidden, (await b1.SendAsync(HttpMethod.Delete, Delete(editor.Id))).StatusCode);
    }

    /// <summary>Segura os locks dos owners (como administrador) para que as DUAS requisições cheguem juntas ao ponto de decisão.</summary>
    private async Task<List<HttpResponseMessage>> RaceAsync(Guid tenant, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using var admin = db.AdminSource();
        await using var connection = await admin.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var hold = new NpgsqlCommand("SELECT user_id FROM tenant_membership WHERE tenant_id = @t AND role = 'owner' FOR UPDATE", connection, transaction))
        {
            hold.Parameters.AddWithValue("t", tenant);
            await using var reader = await hold.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
            }
        }

        var running = requests.Select(r => Task.Run(r)).ToArray();
        await Task.Delay(800); // as duas já estão esperando o lock (ou, sem lock, já tentando gravar)
        await transaction.CommitAsync();
        return [.. await Task.WhenAll(running)];
    }

    [Fact]
    public async Task Duas_remocoes_simultaneas_dos_dois_owners_deixam_ao_menos_um_e_a_segunda_recebe_LAST_OWNER_REQUIRED()
    {
        await using var factory = new AuthApiFactory(db);
        var tenant = await CreateTenantAsync(db);
        var o1 = await CreateMemberAsync(factory, db, tenant, "owner");
        var o2 = await CreateMemberAsync(factory, db, tenant, "owner");
        var b1 = await LoginAsync(factory, o1);
        var b2 = await LoginAsync(factory, o2);
        Assert.Equal(HttpStatusCode.OK, (await b1.MembersAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b2.MembersAsync()).StatusCode);

        // cada owner tenta remover o OUTRO ao mesmo tempo
        var responses = await RaceAsync(
            tenant,
            () => b1.SendAsync(HttpMethod.Delete, Delete(o2.Id)),
            () => b2.SendAsync(HttpMethod.Delete, Delete(o1.Id)));

        Assert.Equal(1L, await ActiveOwnersAsync(db, tenant));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        Assert.Equal("LAST_OWNER_REQUIRED", await Browser.ErrorCodeAsync(loser));
    }

    [Fact]
    public async Task Remocao_e_rebaixamento_simultaneos_dos_dois_owners_pelo_mesmo_ator_deixam_ao_menos_um()
    {
        await using var factory = new AuthApiFactory(db);
        var tenant = await CreateTenantAsync(db);
        var o1 = await CreateMemberAsync(factory, db, tenant, "owner");
        var o2 = await CreateMemberAsync(factory, db, tenant, "owner");
        var b1 = await LoginAsync(factory, o1);
        Assert.Equal(HttpStatusCode.OK, (await b1.MembersAsync()).StatusCode);
        var b1again = b1.CloneWithCookies(factory.CreateClient(NoCookies));

        // o ator se remove e rebaixa o outro, ao mesmo tempo
        var responses = await RaceAsync(
            tenant,
            () => b1.SendAsync(HttpMethod.Delete, Delete(o1.Id)),
            () => b1again.SendAsync(HttpMethod.Put, Role(o2.Id), new { role = "editor" }));

        Assert.Equal(1L, await ActiveOwnersAsync(db, tenant));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Rajadas_sem_barreira_nunca_zeram_os_owners()
    {
        await using var factory = new AuthApiFactory(db);
        for (var round = 0; round < 6; round++)
        {
            var tenant = await CreateTenantAsync(db);
            var o1 = await CreateMemberAsync(factory, db, tenant, "owner");
            var o2 = await CreateMemberAsync(factory, db, tenant, "owner");
            var b1 = await LoginAsync(factory, o1);
            var b2 = await LoginAsync(factory, o2);
            var results = await Task.WhenAll(
                Task.Run(() => b1.SendAsync(HttpMethod.Delete, Delete(o2.Id))),
                Task.Run(() => b2.SendAsync(HttpMethod.Delete, Delete(o1.Id))),
                Task.Run(() => b1.SendAsync(HttpMethod.Put, Role(o2.Id), new { role = "editor" })),
                Task.Run(() => b2.SendAsync(HttpMethod.Put, Role(o1.Id), new { role = "editor" })));

            Assert.True(await ActiveOwnersAsync(db, tenant) >= 1, $"rodada {round}: zero owners ({string.Join(",", results.Select(r => (int)r.StatusCode))})");
        }
    }
}
