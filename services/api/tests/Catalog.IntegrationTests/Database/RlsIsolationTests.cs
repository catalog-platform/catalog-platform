using Catalog.Application.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S1 itens 1, 5, 6 e 8: isolamento A/B, append-only, grant read e caminhos anteriores ao contexto. Direto e via PgBouncer.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RlsIsolationTests(DatabaseFixture db)
{
    private TestSeed Seed => db.Seed;

    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    private static async Task<List<Guid>> TenantIdsAsync(NpgsqlDataSource source, TenantContext? context, string table)
    {
        return await Db.InTxAsync(source, context, (c, tx) =>
            Db.ColumnAsync<Guid>(c, tx, $"SELECT DISTINCT tenant_id FROM {table}")).ConfigureAwait(false);
    }

    // ---- Item 1
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item1_A_ve_so_A_B_ve_so_B_e_sem_contexto_0_linhas(Route route)
    {
        await using var source = db.AppSource(route);
        foreach (var table in new[] { "tenant_membership", "audit_log", "tenant_invitation" })
        {
            Assert.Equal([Seed.TenantA], await TenantIdsAsync(source, new TenantContext(Seed.TenantA, Seed.OwnerA), table));
            Assert.Equal([Seed.TenantB], await TenantIdsAsync(source, new TenantContext(Seed.TenantB, Seed.OwnerB), table));
            Assert.Empty(await TenantIdsAsync(source, null, table));
            // Contexto com usuário mas sem tenant também não enxerga dados de tenant (m_own só libera as PRÓPRIAS memberships).
            if (table != "tenant_membership")
            {
                Assert.Empty(await TenantIdsAsync(source, new TenantContext(null, Seed.OwnerA), table));
            }
        }

        var seedRowsA = await Db.InTxAsync(source, new TenantContext(Seed.TenantA, Seed.OwnerA), (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM audit_log WHERE action = @a", ("a", TestSeed.SeedAction))).ConfigureAwait(false);
        Assert.Equal(3, seedRowsA);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item1_INSERT_cross_tenant_falha_no_banco(Route route)
    {
        await using var source = db.AppSource(route);
        var asA = new TenantContext(Seed.TenantA, Seed.OwnerA);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA,
            "INSERT INTO audit_log (tenant_id, actor_kind, action, entity_type) VALUES (@t, 'user', 'x', 'x')", ("t", Seed.TenantB)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA,
            "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", ("t", Seed.TenantB), ("u", Seed.Guest)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, null,
            "INSERT INTO audit_log (tenant_id, actor_kind, action, entity_type) VALUES (@t, 'user', 'x', 'x')", ("t", Seed.TenantA)));

        // UPDATE/DELETE de linhas do outro tenant: a linha é invisível (0 afetadas), nada muda.
        var affected = await Db.InTxAsync(source, asA, async (c, tx) =>
            await Db.ExecAsync(c, tx, "UPDATE tenant_membership SET role = 'owner' WHERE tenant_id = @t", ("t", Seed.TenantB)).ConfigureAwait(false)
            + await Db.ExecAsync(c, tx, "DELETE FROM tenant_membership WHERE tenant_id = @t", ("t", Seed.TenantB)).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.Equal(0, affected);
    }

    // ---- Item 5
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item5_audit_log_rejeita_UPDATE_DELETE_e_TRUNCATE_como_catalog_app(Route route)
    {
        await using var source = db.AppSource(route);
        var asA = new TenantContext(Seed.TenantA, Seed.OwnerA);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "UPDATE audit_log SET action = 'adulterado'"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "DELETE FROM audit_log"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "TRUNCATE audit_log"));
        // INSERT continua permitido (append-only, não somente-leitura).
        Assert.Null(await Db.SqlStateAsync(source, asA,
            "INSERT INTO audit_log (tenant_id, actor_kind, action, entity_type) VALUES (@t, 'system', 'teste.append', 'x')", ("t", Seed.TenantA)));
    }

    // ---- Item 6
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item6_grant_read_INSERT_e_UPDATE_falham_no_banco(Route route)
    {
        await using var source = db.AppSource(route);
        var read = new TenantContext(Seed.TenantA, Seed.OwnerA, AccessMode.Read);

        // Camada 1: transação READ ONLY.
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, await Db.SqlStateAsync(source, read,
            "INSERT INTO audit_log (tenant_id, actor_kind, action, entity_type) VALUES (@t, 'operator', 'x', 'x')", ("t", Seed.TenantA)));
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, await Db.SqlStateAsync(source, read,
            "UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @t", ("t", Seed.TenantA)));
        // Leitura segue funcionando.
        Assert.Equal([Seed.TenantA], await TenantIdsAsync(source, read, "tenant_membership"));

        // Camada 2: mesmo SEM READ ONLY, access_mode='read' derruba a escrita pelo WITH CHECK (can_write).
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Db.ExecAsync(connection, transaction, "SELECT set_config('app.tenant_id', @t::text, true), set_config('app.user_id', @u::text, true), set_config('app.access_mode', 'read', true)",
            ("t", Seed.TenantA), ("u", Seed.OwnerA));
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            Db.ExecAsync(connection, transaction, "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", ("t", Seed.TenantA), ("u", Seed.Guest)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }

    // ---- Item 8
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item8_login_lista_so_as_proprias_memberships(Route route)
    {
        await using var source = db.AppSource(route);

        Assert.Equal(new[] { Seed.TenantA, Seed.TenantB }.Order(), (await TenantIdsAsync(source, new TenantContext(null, Seed.Multi), "tenant_membership")).Order());
        Assert.Equal([Seed.TenantA], await TenantIdsAsync(source, new TenantContext(null, Seed.EditorA), "tenant_membership"));
        Assert.Equal([Seed.TenantB], await TenantIdsAsync(source, new TenantContext(null, Seed.EditorB), "tenant_membership"));
        // Só as próprias: o usuário Multi não enxerga a membership de OwnerA.
        var others = await Db.InTxAsync(source, new TenantContext(null, Seed.Multi), (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM tenant_membership WHERE user_id <> @u", ("u", Seed.Multi))).ConfigureAwait(false);
        Assert.Equal(0, others);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item8_operador_lista_so_os_proprios_grants_e_o_owner_so_os_do_tenant(Route route)
    {
        await using var source = db.AppSource(route);

        var operatorRows = await Db.InTxAsync(source, new TenantContext(null, Seed.Operator), (c, tx) =>
            Db.ColumnAsync<Guid>(c, tx, "SELECT operator_user_id FROM platform_access_grant")).ConfigureAwait(false);
        Assert.NotEmpty(operatorRows);
        Assert.All(operatorRows, id => Assert.Equal(Seed.Operator, id));

        // Outro usuário sem tenant não vê nada; o owner de A vê só os grants de A.
        Assert.Empty(await TenantIdsAsync(source, new TenantContext(null, Seed.OwnerA), "platform_access_grant"));
        Assert.Empty(await TenantIdsAsync(source, null, "platform_access_grant"));
        Assert.Equal([Seed.TenantA], await TenantIdsAsync(source, new TenantContext(Seed.TenantA, Seed.OwnerA), "platform_access_grant"));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item8_platform_audit_log_aceita_INSERT_e_so_operador_le(Route route)
    {
        await using var source = db.AppSource(route);

        Assert.Null(await Db.SqlStateAsync(source, new TenantContext(Seed.TenantA, Seed.OwnerA),
            "INSERT INTO platform_audit_log (actor_user_id, action) VALUES (@u, 'teste.insert')", ("u", Seed.OwnerA)));

        async Task<long> CountAsync(TenantContext? ctx) => await Db.InTxAsync(source, ctx, (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_audit_log")).ConfigureAwait(false);

        Assert.True(await CountAsync(new TenantContext(null, Seed.Operator)) >= 1);
        Assert.Equal(0, await CountAsync(new TenantContext(Seed.TenantA, Seed.OwnerA)));
        Assert.Equal(0, await CountAsync(null));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, new TenantContext(null, Seed.Operator), "UPDATE platform_audit_log SET action = 'x'"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, new TenantContext(null, Seed.Operator), "DELETE FROM platform_audit_log"));
    }
}
