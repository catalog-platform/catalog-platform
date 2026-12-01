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

    private static readonly HashSet<HttpStatusCode> Expected = [HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.UnprocessableEntity]; // 403/404: o ator foi rebaixado/removido por outra operação da rodada

    [Fact]
    public async Task Stress_de_gestao_de_membros_20_rodadas_x_8_owners_x_20_operacoes_nao_gera_deadlock_e_mantem_ao_menos_um_owner()
    {
        await using var factory = new AuthApiFactory(db);
        var tenant = await CreateTenantAsync(db);
        var owners = new List<Person>();
        var browsers = new List<Browser>();
        for (var i = 0; i < 8; i++)
        {
            var person = await CreateMemberAsync(factory, db, tenant, "owner");
            owners.Add(person);
            browsers.Add(await LoginAsync(factory, person));
        }

        var editors = new List<Person>();
        for (var i = 0; i < 4; i++)
        {
            editors.Add(await CreateMemberAsync(factory, db, tenant, "editor"));
        }

        var everyone = owners.Concat(editors).Select(p => p.Id).ToArray();
        var before = await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()");
        var random = new Random(20261124);
        var statuses = new List<HttpStatusCode>();
        for (var round = 0; round < 20; round++)
        {
            await AuthHarness.ExecAsync(db, "UPDATE tenant_membership SET role = 'owner', status = 'active' WHERE tenant_id = @t", ("t", tenant));
            foreach (var editor in editors)
            {
                await AuthHarness.ExecAsync(db, "UPDATE tenant_membership SET role = 'editor' WHERE tenant_id = @t AND user_id = @u", ("t", tenant), ("u", editor.Id));
            }

            factory.Time.Advance(TimeSpan.FromSeconds(61)); // expira o cache de membership (sem listener) depois do reset direto no banco
            if (round % 4 == 0) // a cada 4 rodadas (4 x 61 s < 5 min) a senha recente é renovada
            {
                foreach (var browserToReauth in browsers)
                {
                    Assert.Equal(HttpStatusCode.NoContent, (await browserToReauth.ReauthAsync()).StatusCode);
                }
            }

            var operations = Enumerable.Range(0, 20).Select(i =>
            {
                var actor = browsers[random.Next(browsers.Count)];
                var target = everyone[random.Next(everyone.Length)];
                return Task.Run(() => (i % 3) switch
                {
                    0 => actor.SendAsync(HttpMethod.Delete, Delete(target)),
                    1 => actor.SendAsync(HttpMethod.Put, Role(target), new { role = "editor" }),
                    _ => actor.SendAsync(HttpMethod.Put, Role(target), new { role = "owner" }),
                });
            }).ToArray();
            statuses.AddRange((await Task.WhenAll(operations)).Select(r => r.StatusCode));
            Assert.True(await ActiveOwnersAsync(db, tenant) >= 1, $"rodada {round}: zero owners");
        }

        Assert.All(statuses, s => Assert.Contains(s, Expected)); // nenhum 500 (deadlock mascarado pelo retry pode virar 500)
        Assert.Contains(HttpStatusCode.NoContent, statuses); // as operacoes foram exercitadas de fato
        Assert.Contains(HttpStatusCode.OK, statuses);
        await Task.Delay(2500); // as estatisticas do servidor sao publicadas com atraso
        var after = await AuthHarness.ScalarAsync<long>(db, "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()");
        Assert.Equal(0L, after - before);
    }

    // I2: a decisao do middleware pode ter ate 60 s; DENTRO da transacao o ator precisa continuar owner ativo.
    [Theory]
    [InlineData("UPDATE tenant_membership SET role = 'editor' WHERE tenant_id = @t AND user_id = @u")]
    [InlineData("UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @t AND user_id = @u")]
    public async Task Ator_rebaixado_ou_desativado_direto_no_banco_com_cache_quente_nao_gerencia_mais_nada(string change)
    {
        await using var factory = new AuthApiFactory(db); // sem listener: o cache segue "owner"
        var tenant = await CreateTenantAsync(db);
        var actor = await CreateMemberAsync(factory, db, tenant, "owner");
        var other = await CreateMemberAsync(factory, db, tenant, "owner");
        await CreateMemberAsync(factory, db, tenant, "owner"); // terceiro owner: rebaixar "other" nao e "o ultimo", so a checagem do ator o barra
        var editor = await CreateMemberAsync(factory, db, tenant, "editor");
        var browser = await LoginAsync(factory, actor);
        Assert.Equal(HttpStatusCode.OK, (await browser.MembersAsync()).StatusCode); // cache quente
        await AuthHarness.ExecAsync(db, change, ("t", tenant), ("u", actor.Id));

        var remove = await browser.SendAsync(HttpMethod.Delete, Delete(editor.Id));
        var promote = await browser.SendAsync(HttpMethod.Put, Role(editor.Id), new { role = "owner" });
        var demoteOther = await browser.SendAsync(HttpMethod.Put, Role(other.Id), new { role = "editor" });

        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, promote.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, demoteOther.StatusCode);
        Assert.Equal("active", await StatusInDbAsync(db, tenant, editor.Id));
        Assert.Equal("editor", await RoleInDbAsync(db, tenant, editor.Id));
        Assert.Equal("owner", await RoleInDbAsync(db, tenant, other.Id));
    }
}
