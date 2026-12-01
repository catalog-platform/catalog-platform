using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Npgsql;
using NpgsqlTypes;

namespace Catalog.IntegrationTests.Tenants;

/// <summary>
/// T15 (RLS e aplicação barram CADA UMA sozinha), I4 (enumeração de app_user), mínimo privilégio de catalog_app/catalog_auth e
/// accept_invitation com tenant ativo (S1 emenda 13), com a SQL de PRODUÇÃO do <see cref="MemberStore"/>.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantDatabaseLayersTests(DatabaseFixture db)
{
    private sealed record Layout(Guid P, Guid Q, Guid OnlyP1, Guid OnlyP2, Guid OnlyQ1, Guid OnlyQ2, Guid Shared);

    private async Task<Guid> NewUserAsync()
    {
        var id = Guid.NewGuid();
        await AuthHarness.ExecAsync(
            db,
            "INSERT INTO app_user (id, user_name, normalized_user_name, email, email_normalized, email_confirmed) VALUES (@i, @e, @e, @e, @e, true)",
            ("i", id), ("e", $"{id:N}@example.test"));
        return id;
    }

    private async Task<Layout> ArrangeAsync()
    {
        var p = await TenantHarness.CreateTenantAsync(db);
        var q = await TenantHarness.CreateTenantAsync(db);
        var l = new Layout(p, q, await NewUserAsync(), await NewUserAsync(), await NewUserAsync(), await NewUserAsync(), await NewUserAsync());
        await TenantHarness.AddMembershipAsync(db, p, l.OnlyP1, "owner");
        await TenantHarness.AddMembershipAsync(db, p, l.OnlyP2, "editor");
        await TenantHarness.AddMembershipAsync(db, q, l.OnlyQ1, "owner");
        await TenantHarness.AddMembershipAsync(db, q, l.OnlyQ2, "editor");
        await TenantHarness.AddMembershipAsync(db, p, l.Shared, "editor");
        await TenantHarness.AddMembershipAsync(db, q, l.Shared, "editor");
        return l;
    }

    private static NpgsqlParameter[] ListParameters(Guid tenant, Guid? after = null) =>
    [
        new("tenant_id", NpgsqlDbType.Uuid) { Value = tenant },
        new("role", NpgsqlDbType.Text) { Value = DBNull.Value },
        new("status", NpgsqlDbType.Text) { Value = DBNull.Value },
        new("after", NpgsqlDbType.Uuid) { Value = (object?)after ?? DBNull.Value },
        new("take", NpgsqlDbType.Integer) { Value = 100 },
    ];

    private static async Task<List<Guid>> UserIdsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<Guid>();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    // ---- T15: o filtro da aplicação segura SOZINHO (superusuário ignora a RLS)
    [Fact]
    public async Task Filtro_da_aplicacao_barra_sozinho_com_a_RLS_fora_de_jogo()
    {
        var l = await ArrangeAsync();
        await using var admin = db.AdminSource();
        await using var connection = await admin.OpenConnectionAsync();

        // controle: sem o filtro, o superusuário (sem RLS) enxerga P e Q — a RLS está mesmo fora de jogo
        var withoutFilter = MemberStore.ListSql.Replace(MemberStore.AppFilter, "m.tenant_id IN (@tenant_id, '" + l.Q + "')", StringComparison.Ordinal);
        Assert.NotEqual(MemberStore.ListSql, withoutFilter);
        var both = await UserIdsAsync(connection, null, withoutFilter, ListParameters(l.P));
        Assert.Contains(l.OnlyQ1, both);

        // a SQL de produção, com tenant P: só P
        var onlyP = await UserIdsAsync(connection, null, MemberStore.ListSql, ListParameters(l.P));
        Assert.Equal(new[] { l.OnlyP1, l.OnlyP2, l.Shared }.Order(), onlyP.Order());
        Assert.DoesNotContain(l.OnlyQ1, onlyP);
        Assert.DoesNotContain(l.OnlyQ2, onlyP);

        // cursor `after` (a paginação): nem com cursor apontando para um usuário de Q nem com o menor cursor possível sai algo de Q
        foreach (var cursor in new[] { l.OnlyQ1, l.OnlyQ2, l.Shared, Guid.Empty })
        {
            var page = await UserIdsAsync(connection, null, MemberStore.ListSql, ListParameters(l.P, cursor));
            Assert.All(page, id => Assert.Contains(id, new[] { l.OnlyP1, l.OnlyP2, l.Shared }));
            Assert.All(page, id => Assert.True(id.CompareTo(cursor) > 0));
        }

        Assert.Equal(3, (await UserIdsAsync(connection, null, MemberStore.ListSql, ListParameters(l.P, Guid.Empty))).Count);

        // por id: usuário de Q com o tenant P = nada
        Assert.Empty(await UserIdsAsync(connection, null, MemberStore.GetSql, new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = l.P }, new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = l.OnlyQ1 }));
        Assert.Single(await UserIdsAsync(connection, null, MemberStore.GetSql, new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = l.P }, new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = l.OnlyP1 }));
    }

    // ---- T15: a RLS segura SOZINHA (consulta de produção SEM o filtro da aplicação, como catalog_app com contexto)
    [Fact]
    public async Task RLS_barra_sozinha_sem_o_filtro_da_aplicacao_inclusive_para_quem_e_membro_dos_dois_tenants()
    {
        var l = await ArrangeAsync();
        await using var app = db.AppSource(Route.PgBouncer);
        var noFilter = MemberStore.ListSql.Replace(MemberStore.AppFilter, "TRUE", StringComparison.Ordinal);
        Assert.NotEqual(MemberStore.ListSql, noFilter);
        var noFilterGet = MemberStore.GetSql.Replace(MemberStore.AppFilter, "TRUE", StringComparison.Ordinal);
        Assert.NotEqual(MemberStore.GetSql, noFilterGet);

        // contexto P (qualquer usuário, inclusive o que também é membro de Q): só as linhas de P
        foreach (var user in new[] { l.OnlyP1, l.Shared })
        {
            var rows = await Db.InTxAsync(app, new TenantContext(l.P, user), (c, tx) => UserIdsAsync(c, tx, noFilter, ListParameters(l.P)));
            Assert.Equal(new[] { l.OnlyP1, l.OnlyP2, l.Shared }.Order(), rows.Order());
        }

        // e mesmo pedindo o tenant Q por parâmetro, o contexto de P decide (nada de Q)
        var spoofed = await Db.InTxAsync(app, new TenantContext(l.P, l.OnlyP1), (c, tx) => UserIdsAsync(c, tx, noFilter, ListParameters(l.Q)));
        Assert.DoesNotContain(l.OnlyQ1, spoofed);
        Assert.DoesNotContain(l.OnlyQ2, spoofed);

        // por id, sem filtro: usuário de Q com contexto P = nada; usuário de P = uma linha
        Assert.Empty(await Db.InTxAsync(app, new TenantContext(l.P, l.OnlyP1), (c, tx) =>
            UserIdsAsync(c, tx, noFilterGet, new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = l.P }, new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = l.OnlyQ1 })));

        // sem contexto de tenant: a RLS devolve só as memberships PRÓPRIAS (listagem do login) e nada de outros usuários
        var own = await Db.InTxAsync(app, new TenantContext(null, l.Shared), (c, tx) => UserIdsAsync(c, tx, noFilter, ListParameters(l.P)));
        Assert.Equal([l.Shared, l.Shared], own);
        Assert.Empty(await Db.InTxAsync(app, new TenantContext(null, null), (c, tx) => UserIdsAsync(c, tx, noFilter, ListParameters(l.P))));
    }

    // ---- I4: catalog_app não enumera app_user
    [Fact]
    public async Task Catalog_app_nao_tem_nenhum_privilegio_em_app_user_e_nenhum_contexto_o_le()
    {
        var l = await ArrangeAsync();
        await using var admin = db.AdminSource();
        await using (var check = admin.CreateCommand("""
            SELECT has_any_column_privilege('catalog_app', 'app_user', 'SELECT'),
                   has_any_column_privilege('catalog_app', 'app_user', 'INSERT'),
                   has_any_column_privilege('catalog_app', 'app_user', 'UPDATE'),
                   (SELECT count(*) FROM information_schema.column_privileges WHERE grantee = 'catalog_app' AND table_name = 'app_user')
            """))
        await using (var reader = await check.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.False(reader.GetBoolean(0));
            Assert.False(reader.GetBoolean(1));
            Assert.False(reader.GetBoolean(2));
            Assert.Equal(0L, reader.GetInt64(3));
        }

        await using var app = db.AppSource(Route.PgBouncer);
        foreach (var context in new TenantContext?[] { null, new(null, l.OnlyP1), new(l.P, l.OnlyP1), new(l.Q, l.OnlyQ1), new(l.P, l.Shared) })
        {
            foreach (var sql in new[] { "SELECT id FROM app_user", "SELECT email_normalized FROM app_user", "SELECT platform_role FROM app_user", "SELECT count(*) FROM app_user", "SELECT status FROM app_user WHERE id = '" + l.OnlyQ1 + "'" })
            {
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await Db.SqlStateAsync(app, context, sql));
            }
        }

        // catalog_auth continua dono do fluxo de identidade
        await using var auth = db.Source("catalog_auth", Route.PgBouncer);
        await using var identity = auth.CreateCommand("SELECT count(*) FROM app_user WHERE id = @i");
        identity.Parameters.AddWithValue("i", l.OnlyP1);
        Assert.Equal(1L, await identity.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Operador_ainda_le_platform_audit_log_pela_funcao_estreita_e_o_membro_comum_nao()
    {
        var l = await ArrangeAsync();
        var operatorId = db.Seed.Operator;
        await using var app = db.AppSource(Route.PgBouncer);
        await Db.InTxAsync(app, new TenantContext(null, l.OnlyP1), (c, tx) =>
            Db.ExecAsync(c, tx, "INSERT INTO platform_audit_log (actor_user_id, action) VALUES (@u, 's4.probe')", ("u", l.OnlyP1)));

        var asOperator = await Db.InTxAsync(app, new TenantContext(null, operatorId), (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_audit_log WHERE action = 's4.probe'"));
        var asMember = await Db.InTxAsync(app, new TenantContext(l.P, l.OnlyP1), (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_audit_log"));
        Assert.True(asOperator >= 1);
        Assert.Equal(0, asMember);

        // a função só devolve um boolean sobre o usuário do PRÓPRIO contexto (não aceita parâmetro)
        Assert.True(await Db.InTxAsync(app, new TenantContext(null, operatorId), (c, tx) => Db.ScalarAsync<bool>(c, tx, "SELECT app.is_platform_operator()")));
        Assert.False(await Db.InTxAsync(app, new TenantContext(null, l.OnlyP1), (c, tx) => Db.ScalarAsync<bool>(c, tx, "SELECT app.is_platform_operator()")));
        Assert.False(await Db.InTxAsync(app, null, (c, tx) => Db.ScalarAsync<bool>(c, tx, "SELECT app.is_platform_operator()")));
    }

    // ---- mínimo privilégio: o conjunto EXATO de GRANTs de catalog_app e catalog_auth
    [Fact]
    public async Task Catalog_app_e_catalog_auth_so_tem_os_GRANTs_necessarios_conjunto_exato()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("""
            SELECT 'TABLE|' || grantee || '|' || table_name || '|' || privilege_type
              FROM information_schema.table_privileges
             WHERE grantee IN ('catalog_app', 'catalog_auth') AND table_schema = 'public'
            UNION ALL
            SELECT 'COLUMN|' || r.rolname || '|' || c.relname || '.' || a.attname || '|' || x.privilege_type
              FROM pg_attribute a
              JOIN pg_class c ON c.oid = a.attrelid
              JOIN pg_namespace n ON n.oid = c.relnamespace AND n.nspname = 'public'
              CROSS JOIN LATERAL aclexplode(a.attacl) x
              JOIN pg_roles r ON r.oid = x.grantee
             WHERE a.attacl IS NOT NULL AND r.rolname IN ('catalog_app', 'catalog_auth')
            UNION ALL
            SELECT 'FUNCTION|' || grantee || '|' || routine_name || '|' || privilege_type
              FROM information_schema.routine_privileges
             WHERE grantee IN ('catalog_app', 'catalog_auth') AND routine_schema = 'app'
            UNION ALL
            SELECT 'POLICY|' || tablename || '|' || policyname FROM pg_policies WHERE 'catalog_app' = ANY (roles)
            """);
        await using var reader = await command.ExecuteReaderAsync();
        var actual = new SortedSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            actual.Add(reader.GetString(0));
        }

        Assert.Equal(ExpectedGrants, actual);
    }

    // Conjunto EXATO (S4). Notas: (1) catalog_app NÃO tem nada em app_user (I4); (2) DELETE em tenant_membership/tenant_invitation vem dos
    // default privileges da S1 e a API NÃO o usa (desativa em vez de apagar): lacuna de mínimo privilégio registrada para a S6;
    // (3) catalog_auth não toca tabela de tenant. Qualquer GRANT/POLICY/FUNCTION novo tem de entrar aqui por PR, com justificativa.
    private static readonly SortedSet<string> ExpectedGrants = new(StringComparer.Ordinal)
    {
        "COLUMN|catalog_app|platform_access_grant.approved_by_owner_id|UPDATE",
        "COLUMN|catalog_app|platform_access_grant.revoked_at|UPDATE",
        "COLUMN|catalog_app|platform_access_grant.status|UPDATE",
        "FUNCTION|catalog_app|accept_invitation|EXECUTE",
        "FUNCTION|catalog_app|can_write|EXECUTE",
        "FUNCTION|catalog_app|current_tenant_id|EXECUTE",
        "FUNCTION|catalog_app|current_user_id|EXECUTE",
        "FUNCTION|catalog_app|cancel_grant|EXECUTE",
        "FUNCTION|catalog_app|is_platform_operator|EXECUTE",
        "FUNCTION|catalog_app|request_grant|EXECUTE",
        "FUNCTION|catalog_app|create_tenant|EXECUTE",
        "FUNCTION|catalog_app|set_tenant_status|EXECUTE",
        "FUNCTION|catalog_app|invite_first_owner|EXECUTE",
        "FUNCTION|catalog_app|request_domain|EXECUTE",
        "FUNCTION|catalog_app|verify_domain|EXECUTE",
        "FUNCTION|catalog_app|remove_domain|EXECUTE",
        "POLICY|audit_log|a_ins",
        "POLICY|audit_log|a_sel",
        "POLICY|platform_access_grant|g_operator",
        "POLICY|platform_access_grant|g_tenant_sel",
        "POLICY|platform_access_grant|g_tenant_upd",
        "POLICY|platform_audit_log|p_ins",
        "POLICY|platform_audit_log|p_sel",
        "POLICY|tenant_invitation|i_by_tenant",
        "POLICY|tenant_membership|m_by_tenant",
        "POLICY|tenant_membership|m_own",
        "TABLE|catalog_app|__EFMigrationsHistory|SELECT",
        "TABLE|catalog_app|audit_log|INSERT",
        "TABLE|catalog_app|audit_log|SELECT",
        "TABLE|catalog_app|platform_access_grant|SELECT",
        "TABLE|catalog_app|platform_audit_log|INSERT",
        "TABLE|catalog_app|platform_audit_log|SELECT",
        "TABLE|catalog_app|service_client|SELECT",
        "TABLE|catalog_app|tenant_domain|SELECT",
        "TABLE|catalog_app|tenant_invitation|DELETE",
        "TABLE|catalog_app|tenant_invitation|INSERT",
        "TABLE|catalog_app|tenant_invitation|SELECT",
        "TABLE|catalog_app|tenant_invitation|UPDATE",
        "TABLE|catalog_app|tenant_membership|DELETE",
        "TABLE|catalog_app|tenant_membership|INSERT",
        "TABLE|catalog_app|tenant_membership|SELECT",
        "TABLE|catalog_app|tenant_membership|UPDATE",
        "TABLE|catalog_app|tenant|SELECT",
        "TABLE|catalog_auth|__EFMigrationsHistory|SELECT",
        "TABLE|catalog_auth|app_user_claim|DELETE",
        "TABLE|catalog_auth|app_user_claim|INSERT",
        "TABLE|catalog_auth|app_user_claim|SELECT",
        "TABLE|catalog_auth|app_user_claim|UPDATE",
        "TABLE|catalog_auth|app_user_login|DELETE",
        "TABLE|catalog_auth|app_user_login|INSERT",
        "TABLE|catalog_auth|app_user_login|SELECT",
        "TABLE|catalog_auth|app_user_login|UPDATE",
        "TABLE|catalog_auth|app_user_token|DELETE",
        "TABLE|catalog_auth|app_user_token|INSERT",
        "TABLE|catalog_auth|app_user_token|SELECT",
        "TABLE|catalog_auth|app_user_token|UPDATE",
        "TABLE|catalog_auth|app_user|INSERT",
        "TABLE|catalog_auth|app_user|SELECT",
        "TABLE|catalog_auth|app_user|UPDATE",
        "TABLE|catalog_auth|auth_event|INSERT",
        "TABLE|catalog_auth|auth_event|SELECT",
        "TABLE|catalog_auth|auth_lockout|DELETE",
        "TABLE|catalog_auth|auth_lockout|INSERT",
        "TABLE|catalog_auth|auth_lockout|SELECT",
        "TABLE|catalog_auth|auth_lockout|UPDATE",
        "TABLE|catalog_auth|mfa_recovery_code|DELETE",
        "TABLE|catalog_auth|mfa_recovery_code|INSERT",
        "TABLE|catalog_auth|mfa_recovery_code|SELECT",
        "TABLE|catalog_auth|mfa_recovery_code|UPDATE",
        "TABLE|catalog_auth|data_protection_key|DELETE",
        "TABLE|catalog_auth|data_protection_key|INSERT",
        "TABLE|catalog_auth|data_protection_key|SELECT",
        "TABLE|catalog_auth|data_protection_key|UPDATE",
    };

    // ---- accept_invitation passa a exigir tenant ativo (S1 emenda 13)
    [Fact]
    public async Task Accept_invitation_recusa_convite_de_tenant_suspenso_ou_em_offboarding_com_o_mesmo_erro_e_aceita_o_ativo()
    {
        await using var app = db.AppSource(Route.PgBouncer);
        var results = new Dictionary<string, string?>();
        foreach (var status in new[] { "active", "suspended", "offboarding" })
        {
            var tenant = await TenantHarness.CreateTenantAsync(db, status);
            var inviter = await NewUserAsync();
            await TenantHarness.AddMembershipAsync(db, tenant, inviter, "owner");
            var invitee = await NewUserAsync();
            var email = await AuthHarness.ScalarAsync<string>(db, "SELECT email_normalized FROM app_user WHERE id = @i", ("i", invitee));
            var token = TestSeed.TokenHash(Guid.NewGuid().ToString());
            await AuthHarness.ExecAsync(
                db,
                "INSERT INTO tenant_invitation (tenant_id, email_normalized, role, token_hash, expires_at, invited_by) VALUES (@t, @e, 'editor', @h, now() + interval '1 hour', @u)",
                ("t", tenant), ("e", email), ("h", token), ("u", inviter));

            results[status] = await Db.SqlStateAsync(app, new TenantContext(null, invitee), "SELECT * FROM app.accept_invitation(@h)", ("h", token));
            var memberships = await AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_membership WHERE tenant_id = @t AND user_id = @u", ("t", tenant), ("u", invitee));
            Assert.Equal(status == "active" ? 1L : 0L, memberships);
        }

        Assert.Null(results["active"]);
        Assert.Equal("CT001", results["suspended"]); // a MESMA recusa de convite expirado/usado/inexistente: sem oráculo de status do tenant
        Assert.Equal("CT001", results["offboarding"]);

        // catalog_definer só ganhou (id, status) de tenant — e nada mais
        await using var admin = db.AdminSource();
        await using var grants = admin.CreateCommand("SELECT column_name::text FROM information_schema.column_privileges WHERE grantee = 'catalog_definer' AND table_name = 'tenant' AND privilege_type = 'SELECT' ORDER BY 1");
        await using var reader = await grants.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        Assert.Equal(["id", "status"], columns);
    }
}
