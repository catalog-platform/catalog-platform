using Catalog.Application.Persistence;
using Catalog.IntegrationTests.Auth;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S5c (banco): as funções de ciclo de vida (migration 0008) recusam quem não é operador/owner ativo MESMO se a aplicação errar, e catalog_app não escreve direto.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class LifecycleFunctionTests(DatabaseFixture db)
{
    private static readonly byte[] Hash = new byte[32];

    private TestSeed Seed => db.Seed;

    private async Task<string?> StateAsync(Guid? user, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var app = db.AppSource(Route.Direct);
        try
        {
            await Db.InTxAsync(app, new TenantContext(null, user), (c, tx) => Db.ExecAsync(c, tx, sql, parameters));
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
    }

    [Fact]
    public async Task Funcoes_de_plataforma_recusam_owner_editor_e_contexto_sem_usuario_e_a_de_owner_recusa_quem_nao_e_owner_do_tenant()
    {
        var slug = PublicSite.PublicDb.Unique("fn");
        var host = $"fn-{Guid.NewGuid():N}.exemplo.com.br";
        foreach (var user in new Guid?[] { Seed.OwnerA, Seed.EditorA, null })
        {
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.create_tenant(@s, 'Loja')", ("s", slug)));
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.set_tenant_status(@t, true)", ("t", Seed.TenantA)));
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.invite_first_owner(@t, 'a@b.test', @h)", ("t", Seed.TenantA), ("h", Hash)));
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.verify_domain(@d, @h, false)", ("d", Guid.NewGuid()), ("h", Hash)));
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.request_domain(@t, @n, @h, true)", ("t", Seed.TenantA), ("n", host), ("h", Hash)));
            Assert.Equal("CT002", await StateAsync(user, "SELECT app.remove_domain(@d, true)", ("d", Guid.NewGuid())));
        }

        // Pedido de owner (as_operator = false): só owner ATIVO do PRÓPRIO tenant. Editor, owner de outro tenant e operador sem membership: CT002.
        Assert.Equal("CT002", await StateAsync(Seed.EditorA, "SELECT app.request_domain(@t, @n, @h, false)", ("t", Seed.TenantA), ("n", host), ("h", Hash)));
        Assert.Equal("CT002", await StateAsync(Seed.OwnerA, "SELECT app.request_domain(@t, @n, @h, false)", ("t", Seed.TenantB), ("n", host), ("h", Hash)));
        Assert.Equal("CT002", await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, @n, @h, false)", ("t", Seed.TenantA), ("n", host), ("h", Hash)));
        Assert.Equal("CT002", await StateAsync(null, "SELECT app.request_domain(@t, @n, @h, false)", ("t", Seed.TenantA), ("n", host), ("h", Hash)));

        // O operador entra pelo caminho de operador e o owner pelo seu; parâmetros ruins = CT003.
        Assert.Equal("CT003", await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, 'Maiuscula.Exemplo.com', @h, true)", ("t", Seed.TenantA), ("h", Hash)));
        Assert.Equal("CT003", await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, @n, @h, true)", ("t", Seed.TenantA), ("n", host), ("h", new byte[5])));
        Assert.Equal("CT003", await StateAsync(Seed.Operator, "SELECT app.create_tenant('Slug Invalido', 'Loja')"));
        Assert.Equal("CT004", await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, @n, @h, true)", ("t", Guid.NewGuid()), ("n", host), ("h", Hash)));
        Assert.Null(await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, @n, @h, true)", ("t", Seed.TenantA), ("n", host), ("h", Hash)));
        Assert.Equal("CT007", await StateAsync(Seed.Operator, "SELECT app.request_domain(@t, @n, @h, true)", ("t", Seed.TenantB), ("n", host), ("h", Hash)));
    }

    [Fact]
    public async Task Owner_de_A_nao_cancela_dominio_pendente_de_B_e_catalog_app_nao_escreve_direto_em_tenant_nem_em_tenant_domain()
    {
        var domainB = Guid.NewGuid();
        await AuthHarness.ExecAsync(
            db,
            "INSERT INTO tenant_domain (id, tenant_id, hostname, status, verification_token_hash, verification_expires_at) VALUES (@d, @t, @h, 'pending', @k, now() + interval '1 day')",
            ("d", domainB), ("t", Seed.TenantB), ("h", $"b-{Guid.NewGuid():N}.exemplo.com.br"), ("k", Hash));

        Assert.Equal("CT004", await StateAsync(Seed.OwnerA, "SELECT app.remove_domain(@d, false)", ("d", domainB)));
        Assert.Equal("CT004", await StateAsync(Seed.EditorB, "SELECT app.remove_domain(@d, false)", ("d", domainB)));
        Assert.Equal("pending", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainB)));
        Assert.Null(await StateAsync(Seed.OwnerB, "SELECT app.remove_domain(@d, false)", ("d", domainB))); // o owner certo cancela
        Assert.Equal("removed", await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_domain WHERE id = @d", ("d", domainB)));

        // Sem função: INSERT/UPDATE/DELETE direto como catalog_app falha por privilégio (I2), com contexto de operador ou de owner.
        foreach (var user in new Guid?[] { Seed.Operator, Seed.OwnerA })
        {
            Assert.Equal("42501", await StateAsync(user, "INSERT INTO tenant (slug, display_name) VALUES ('direto', 'Direto')"));
            Assert.Equal("42501", await StateAsync(user, "UPDATE tenant SET status = 'suspended' WHERE id = @t", ("t", Seed.TenantA)));
            Assert.Equal("42501", await StateAsync(user, "UPDATE tenant_domain SET status = 'verified' WHERE id = @d", ("d", domainB)));
            Assert.Equal("42501", await StateAsync(user, "INSERT INTO tenant_domain (tenant_id, hostname) VALUES (@t, 'direto.exemplo.com.br')", ("t", Seed.TenantA)));
            Assert.Equal("42501", await StateAsync(user, "DELETE FROM tenant_domain WHERE id = @d", ("d", domainB)));
            Assert.Equal("42501", await StateAsync(user, "INSERT INTO tenant_invitation (tenant_id, email_normalized, role, token_hash, expires_at, invited_by) VALUES (@t, 'X@Y.TEST', 'owner', @h, now() + interval '1 day', @u)", ("t", Seed.TenantA), ("h", Hash), ("u", Seed.OwnerA)));
        }
    }
}
