using Catalog.Application.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>Rodada de revisão de segurança do PR #33: I2 (tenant/tenant_domain somente leitura), I3 (aprovação de grant) e CREATE do definer.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReviewRoundTests(DatabaseFixture db)
{
    private TestSeed Seed => db.Seed;

    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    // ---- I2
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task I2_catalog_app_nao_escreve_em_tenant_nem_tenant_domain_mesmo_com_contexto_do_tenant_A(Route route)
    {
        await using var source = db.AppSource(route);
        var asA = new TenantContext(Seed.TenantA, Seed.OwnerA);

        // Suspender B / plantar hostname em B: negado no banco (42501).
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "UPDATE tenant SET status = 'suspended' WHERE id = @t", ("t", Seed.TenantB)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA,
            "INSERT INTO tenant_domain (tenant_id, hostname) VALUES (@t, 'plantado.example.test')", ("t", Seed.TenantB)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "UPDATE tenant_domain SET status = 'removed' WHERE tenant_id = @t", ("t", Seed.TenantB)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "INSERT INTO tenant (slug, display_name) VALUES ('novo', 'Novo')"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asA, "DELETE FROM tenant"));

        // Leitura continua funcionando (resolução de host e telas).
        var count = await Db.InTxAsync(source, asA, (c, tx) => Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM tenant"));
        Assert.True(count >= 2);
    }

    // ---- I3
    private async Task<Guid> NewRequestedGrantAsync(Guid tenant)
    {
        await using var app = db.AppSource(Route.Direct);
        return await Db.InTxAsync(app, new TenantContext(null, Seed.Operator), (c, tx) =>
            Db.ScalarAsync<Guid>(c, tx, "SELECT app.request_grant(@t, 'read', 'revisao', 30, false)", ("t", tenant)));
    }

    private static Task<string?> ApproveAsync(NpgsqlDataSource source, TenantContext context, Guid grant, Guid approver) =>
        Db.SqlStateAsync(source, context, "UPDATE platform_access_grant SET status = 'approved', approved_by_owner_id = @a WHERE id = @g", ("a", approver), ("g", grant));

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task I3_owner_aprova_a_si_mesmo_ok_mas_nao_com_uuid_de_outro_owner(Route route)
    {
        await using var source = db.AppSource(route);
        var grant = await NewRequestedGrantAsync(Seed.TenantA);
        var asOwner = new TenantContext(Seed.TenantA, Seed.OwnerA);

        // Segundo owner REAL em A (usuário novo, arranjo feito pelo admin), para provar que o uuid de outro owner é rejeitado.
        var otherOwner = Guid.NewGuid();
        await using (var auth = db.Source("catalog_auth", Route.Direct))
        {
            await TestSeed.InsertUserAsync(auth, otherOwner, $"outro-owner-{otherOwner:N}@example.test", null, true);
        }

        await using (var admin = db.AdminSource())
        await using (var cmd = admin.CreateCommand("INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'owner') ON CONFLICT (tenant_id, user_id) DO UPDATE SET role = 'owner'"))
        {
            cmd.Parameters.AddWithValue("t", Seed.TenantA);
            cmd.Parameters.AddWithValue("u", otherOwner);
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, asOwner, grant, otherOwner)); // outro owner real
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, asOwner, grant, Seed.OwnerB)); // owner de outro tenant
        Assert.Null(await ApproveAsync(source, asOwner, grant, Seed.OwnerA)); // a si mesmo

        var status = await Db.InTxAsync(source, asOwner, (c, tx) => Db.ScalarAsync<string>(c, tx, "SELECT status FROM platform_access_grant WHERE id = @g", ("g", grant)));
        Assert.Equal("approved", status);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task I3_editor_nao_aprova_nem_revoga_grant_nem_com_o_proprio_uuid(Route route)
    {
        await using var source = db.AppSource(route);
        var grant = await NewRequestedGrantAsync(Seed.TenantA);
        var asEditor = new TenantContext(Seed.TenantA, Seed.EditorA);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, asEditor, grant, Seed.EditorA)); // editor a si mesmo
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, asEditor, grant, Seed.OwnerA)); // editor com uuid do owner
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(source, asEditor,
            "UPDATE platform_access_grant SET status = 'revoked', revoked_at = now() WHERE id = @g", ("g", grant)));
    }

    [Fact]
    public async Task I3_transicoes_de_status_invalidas_sao_barradas_pelo_banco()
    {
        await using var source = db.AppSource(Route.Direct);
        var asOwner = new TenantContext(Seed.TenantA, Seed.OwnerA);
        var grant = await NewRequestedGrantAsync(Seed.TenantA);

        Assert.Null(await ApproveAsync(source, asOwner, grant, Seed.OwnerA));
        // approved -> requested
        Assert.Equal(PostgresErrorCodes.CheckViolation, await Db.SqlStateAsync(source, asOwner, "UPDATE platform_access_grant SET status = 'requested' WHERE id = @g", ("g", grant)));
        // approved -> revoked ok; revoked -> approved nao
        Assert.Null(await Db.SqlStateAsync(source, asOwner, "UPDATE platform_access_grant SET status = 'revoked', revoked_at = now() WHERE id = @g", ("g", grant)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await ApproveAsync(source, asOwner, grant, Seed.OwnerA));
    }


    private async Task<Guid> NewOwnerAsync()
    {
        var id = Guid.NewGuid();
        await using (var auth = db.Source("catalog_auth", Route.Direct))
        {
            await TestSeed.InsertUserAsync(auth, id, $"owner2-{id:N}@example.test", null, true);
        }

        await using var admin = db.AdminSource();
        await using var cmd = admin.CreateCommand("INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'owner')");
        cmd.Parameters.AddWithValue("t", Seed.TenantA);
        cmd.Parameters.AddWithValue("u", id);
        await cmd.ExecuteNonQueryAsync();
        return id;
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task I3_segundo_owner_revoga_e_expira_grant_aprovado_por_outro_owner(Route route)
    {
        await using var source = db.AppSource(route);
        var owner2 = new TenantContext(Seed.TenantA, await NewOwnerAsync());
        var asOwner1 = new TenantContext(Seed.TenantA, Seed.OwnerA);

        var toRevoke = await NewRequestedGrantAsync(Seed.TenantA);
        Assert.Null(await ApproveAsync(source, asOwner1, toRevoke, Seed.OwnerA));
        Assert.Null(await Db.SqlStateAsync(source, owner2, "UPDATE platform_access_grant SET status = 'revoked', revoked_at = now() WHERE id = @g", ("g", toRevoke)));

        var toExpire = await NewRequestedGrantAsync(Seed.TenantA);
        Assert.Null(await ApproveAsync(source, asOwner1, toExpire, Seed.OwnerA));
        Assert.Null(await Db.SqlStateAsync(source, owner2, "UPDATE platform_access_grant SET status = 'expired' WHERE id = @g", ("g", toExpire)));

        // Aprovar em nome de outro owner continua barrado, e o aprovador gravado não pode ser trocado por revogação.
        var grant = await NewRequestedGrantAsync(Seed.TenantA);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, asOwner1, grant, owner2.UserId!.Value));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await ApproveAsync(source, owner2, grant, Seed.OwnerA));
    }

    [Fact]
    public async Task I3_aprovar_sem_preencher_o_aprovador_falha_no_CHECK()
    {
        await using var source = db.AppSource(Route.Direct);
        var grant = await NewRequestedGrantAsync(Seed.TenantA);

        Assert.Equal(PostgresErrorCodes.CheckViolation, await Db.SqlStateAsync(source, new TenantContext(Seed.TenantA, Seed.OwnerA),
            "UPDATE platform_access_grant SET status = 'approved' WHERE id = @g", ("g", grant)));
    }

    // ---- Sugestão S3
    [Fact]
    public async Task Definer_nao_tem_CREATE_no_schema_app_depois_da_migration()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT has_schema_privilege('catalog_definer', 'app', 'CREATE'), has_schema_privilege('catalog_definer', 'public', 'CREATE')");
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(reader.GetBoolean(0));
        Assert.False(reader.GetBoolean(1));
    }
}
