using Catalog.Application.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S1 item 7: app.accept_invitation, app.request_grant e os privilégios de catalog_definer (ADR d, N2b).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DefinerFunctionTests(DatabaseFixture db)
{
    private const string AcceptSql = "SELECT o_tenant_id, o_role FROM app.accept_invitation(@h)";
    private TestSeed Seed => db.Seed;

    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    private async Task<Guid> NewUserAsync(string prefix, bool confirmed = true)
    {
        var id = Guid.NewGuid();
        await using var auth = db.Source("catalog_auth", Route.Direct);
        await TestSeed.InsertUserAsync(auth, id, $"{prefix}-{id:N}@example.test", null, confirmed);
        return id;
    }

    private async Task<string> EmailOfAsync(Guid user)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT email_normalized FROM app_user WHERE id = @id");
        command.Parameters.AddWithValue("id", user);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Cria um convite (como catalog_app, com contexto de escrita no tenant) e devolve o token em claro.</summary>
    private async Task<byte[]> NewInvitationAsync(Guid tenant, string email, string expiresExpression = "now() + interval '72 hours'")
    {
        var hash = TestSeed.TokenHash(Guid.NewGuid().ToString("N"));
        var owner = tenant == Seed.TenantA ? Seed.OwnerA : Seed.OwnerB;
        await using var app = db.AppSource(Route.Direct);
        await Db.InTxAsync(app, new TenantContext(tenant, owner), (c, tx) => Db.ExecAsync(c, tx,
            $"INSERT INTO tenant_invitation (tenant_id, email_normalized, role, token_hash, expires_at, invited_by) VALUES (@t, @e, 'editor', @h, {expiresExpression}, @u)",
            ("t", tenant), ("e", email), ("h", hash), ("u", owner)));
        return hash;
    }

    private async Task<string?> AcceptStateAsync(NpgsqlDataSource app, Guid? user, byte[] hash)
    {
        try
        {
            await Db.InTxAsync(app, new TenantContext(null, user), (c, tx) => Db.ExecAsync(c, tx, AcceptSql, ("h", hash)));
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item7_aceita_convite_valido_usando_o_usuario_do_contexto(Route route)
    {
        var user = await NewUserAsync("aceita");
        var hash = await NewInvitationAsync(Seed.TenantA, await EmailOfAsync(user));
        await using var app = db.AppSource(route);

        var (tenant, role) = await Db.InTxAsync(app, new TenantContext(null, user), async (c, tx) =>
        {
            await using var command = Db.Command(c, tx, AcceptSql, ("h", hash));
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            return (reader.GetGuid(0), reader.GetString(1));
        });

        Assert.Equal(Seed.TenantA, tenant);
        Assert.Equal("editor", role);
        // O usuário passa a ver a PRÓPRIA membership (m_own) e a auditoria foi gravada no tenant do convite.
        var memberships = await Db.InTxAsync(app, new TenantContext(null, user), (c, tx) => Db.ColumnAsync<Guid>(c, tx, "SELECT tenant_id FROM tenant_membership"));
        Assert.Equal([Seed.TenantA], memberships);
        var audited = await Db.InTxAsync(app, new TenantContext(Seed.TenantA, user), (c, tx) =>
            Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM audit_log WHERE action = 'invitation.accepted' AND actor_user_id = @u", ("u", user)));
        Assert.Equal(1, audited);
    }

    [Fact]
    public async Task Item7_token_usado_expirado_email_diferente_e_nao_confirmado_falham_com_o_mesmo_erro()
    {
        await using var app = db.AppSource(Route.Direct);

        // usado
        var user = await NewUserAsync("usado");
        var email = await EmailOfAsync(user);
        var used = await NewInvitationAsync(Seed.TenantA, email);
        Assert.Null(await AcceptStateAsync(app, user, used));
        Assert.Equal("CT001", await AcceptStateAsync(app, user, used));

        // expirado
        var expiredUser = await NewUserAsync("expirado");
        var expired = await NewInvitationAsync(Seed.TenantA, await EmailOfAsync(expiredUser), "now() - interval '1 second'");
        Assert.Equal("CT001", await AcceptStateAsync(app, expiredUser, expired));

        // e-mail diferente do convite (outro usuário, confirmado, tenta usar o token alheio)
        var victim = await NewUserAsync("vitima");
        var stranger = await NewUserAsync("intruso");
        var forVictim = await NewInvitationAsync(Seed.TenantB, await EmailOfAsync(victim));
        Assert.Equal("CT001", await AcceptStateAsync(app, stranger, forVictim));
        Assert.Null(await AcceptStateAsync(app, victim, forVictim));

        // e-mail não confirmado
        var unconfirmed = await NewUserAsync("naoconf", confirmed: false);
        var forUnconfirmed = await NewInvitationAsync(Seed.TenantA, await EmailOfAsync(unconfirmed));
        Assert.Equal("CT001", await AcceptStateAsync(app, unconfirmed, forUnconfirmed));

        // sem usuário no contexto, token inexistente e token nulo
        Assert.Equal("CT001", await AcceptStateAsync(app, null, forUnconfirmed));
        Assert.Equal("CT001", await AcceptStateAsync(app, user, TestSeed.TokenHash("nao-existe")));
    }

    [Fact]
    public async Task Item7_a_funcao_nao_aceita_convite_de_outro_tenant_para_o_usuario_errado_e_cada_convite_so_vale_para_seu_tenant()
    {
        // O convidado do seed tem convites em A e em B com o MESMO e-mail; cada token só concede o seu tenant.
        await using var app = db.AppSource(Route.Direct);
        var (tenant, _) = await Db.InTxAsync(app, new TenantContext(null, Seed.Guest), async (c, tx) =>
        {
            await using var command = Db.Command(c, tx, AcceptSql, ("h", TestSeed.TokenHash(TestSeed.TokenB)));
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            return (reader.GetGuid(0), reader.GetString(1));
        });
        Assert.Equal(Seed.TenantB, tenant);

        var memberships = await Db.InTxAsync(app, new TenantContext(null, Seed.Guest), (c, tx) => Db.ColumnAsync<Guid>(c, tx, "SELECT tenant_id FROM tenant_membership"));
        Assert.Equal([Seed.TenantB], memberships);
    }

    [Fact]
    public async Task Item7_politica_d_inv_sel_so_expoe_o_convite_do_token_em_uso()
    {
        // Como o próprio catalog_definer (SET ROLE pelo admin): sem hash definido, nenhum convite; com o hash de A, só o de A.
        await using var admin = db.AdminSource();
        await using var connection = await admin.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Db.ExecAsync(connection, transaction, "SET LOCAL ROLE catalog_definer");
        Assert.Equal(0L, await Db.ScalarAsync<long>(connection, transaction, "SELECT count(*) FROM tenant_invitation"));

        await Db.ExecAsync(connection, transaction, "SELECT set_config('app.pending_token_hash', encode(@h, 'hex'), true)", ("h", TestSeed.TokenHash(TestSeed.TokenA)));
        var tenants = await Db.ColumnAsync<Guid>(connection, transaction, "SELECT tenant_id FROM tenant_invitation");
        Assert.Equal([Seed.TenantA], tenants);

        // catalog_definer não tem DELETE nem UPDATE além de accepted_at.
        var ex = await Assert.ThrowsAsync<PostgresException>(() => Db.ExecAsync(connection, transaction, "DELETE FROM tenant_invitation"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }

    [Fact]
    public async Task Item7_privilegios_e_politicas_de_catalog_definer_sao_exatamente_os_do_ADR()
    {
        await using var admin = db.AdminSource();

        async Task<SortedSet<string>> SetAsync(string sql)
        {
            await using var command = admin.CreateCommand(sql);
            await using var reader = await command.ExecuteReaderAsync();
            var set = new SortedSet<string>(StringComparer.Ordinal);
            while (await reader.ReadAsync())
            {
                set.Add(reader.GetString(0));
            }

            return set;
        }

        // GRANTs de tabela inteira (information_schema.table_privileges não lista privilégios de coluna).
        var tableGrants = await SetAsync("SELECT table_name || ':' || privilege_type FROM information_schema.table_privileges WHERE grantee = 'catalog_definer' AND table_schema = 'public'");
        Assert.Equal(
            new SortedSet<string>(StringComparer.Ordinal)
            {
                "audit_log:INSERT",
                "platform_access_grant:INSERT",
                "platform_access_grant:SELECT",
                "platform_audit_log:INSERT",
                "tenant_domain:SELECT",
                "tenant_invitation:INSERT",
                "tenant_invitation:SELECT",
                "tenant_membership:INSERT",
                "tenant_membership:SELECT",
            },
            tableGrants);

        // GRANTs por coluna (UPDATE (accepted_at); SELECT em colunas não sensíveis de app_user).
        var columnGrants = await SetAsync("SELECT table_name || '.' || column_name || ':' || privilege_type FROM information_schema.column_privileges WHERE grantee = 'catalog_definer' AND table_schema = 'public' AND ((table_name = 'tenant_invitation' AND privilege_type = 'UPDATE') OR table_name = 'app_user' OR table_name = 'tenant' OR (table_name = 'tenant_domain' AND privilege_type <> 'SELECT'))");
        Assert.Equal(
            new SortedSet<string>(StringComparer.Ordinal)
            {
                "tenant_invitation.accepted_at:UPDATE",
                "app_user.id:SELECT",
                "app_user.email_normalized:SELECT",
                "app_user.email_confirmed:SELECT",
                "app_user.platform_role:SELECT",
                "app_user.status:SELECT",
                "tenant.id:SELECT",
                "tenant.status:SELECT",
                "tenant.id:INSERT",
                "tenant.slug:INSERT",
                "tenant.display_name:INSERT",
                "tenant.status:UPDATE",
                "tenant_domain.id:INSERT",
                "tenant_domain.tenant_id:INSERT",
                "tenant_domain.hostname:INSERT",
                "tenant_domain.status:INSERT",
                "tenant_domain.verification_token_hash:INSERT",
                "tenant_domain.verification_expires_at:INSERT",
                "tenant_domain.status:UPDATE",
                "tenant_domain.is_primary:UPDATE",
                "tenant_domain.verified_at:UPDATE",
                "tenant_domain.verified_by:UPDATE",
                "tenant_domain.verification_token_hash:UPDATE",
                "tenant_domain.verification_expires_at:UPDATE",
            },
            columnGrants);

        var policies = await SetAsync("SELECT policyname::text FROM pg_policies WHERE 'catalog_definer' = ANY (roles)");
        Assert.Equal(
            new SortedSet<string>(StringComparer.Ordinal) { "d_aud_ins", "d_grant", "d_grant_s", "d_grant_upd", "d_inv_ins", "d_inv_pending", "d_inv_sel", "d_inv_upd", "d_mem_ins", "d_mem_sel", "d_paudit" },
            policies);

        // Donas: catalog_definer, SECURITY DEFINER, search_path fixo, dono sem BYPASSRLS/superuser/login.
        await using var functions = admin.CreateCommand("""
            SELECT p.proname::text, r.rolname::text, p.prosecdef, p.proconfig::text, r.rolbypassrls, r.rolsuper, r.rolcanlogin
              FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner JOIN pg_namespace n ON n.oid = p.pronamespace
             WHERE n.nspname = 'app' AND p.proname IN ('accept_invitation', 'request_grant', 'cancel_grant', 'platform_actor', 'create_tenant', 'set_tenant_status', 'invite_first_owner', 'request_domain', 'verify_domain', 'remove_domain') ORDER BY 1
            """);
        await using var reader2 = await functions.ExecuteReaderAsync();
        var seen = 0;
        while (await reader2.ReadAsync())
        {
            seen++;
            Assert.Equal("catalog_definer", reader2.GetString(1));
            Assert.True(reader2.GetBoolean(2));
            Assert.Contains("search_path=pg_catalog, public, pg_temp", reader2.GetString(3), StringComparison.Ordinal);
            Assert.False(reader2.GetBoolean(4));
            Assert.False(reader2.GetBoolean(5));
            Assert.False(reader2.GetBoolean(6));
        }

        Assert.Equal(10, seen);
    }

    [Fact]
    public async Task Item7_accept_invitation_nao_tem_user_id_por_parametro()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT pg_get_function_identity_arguments('app.accept_invitation(bytea)'::regprocedure)");
        var args = (string)(await command.ExecuteScalarAsync())!;
        Assert.DoesNotContain("user", args, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("p_token_hash bytea", args, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item7_request_grant_cria_o_grant_e_a_linha_de_auditoria_na_mesma_transacao(Route route)
    {
        await using var app = db.AppSource(route);
        var operatorContext = new TenantContext(null, Seed.Operator);

        var (grantId, hasGrant, hasAudit) = await Db.InTxAsync(app, operatorContext, async (c, tx) =>
        {
            var id = await Db.ScalarAsync<Guid>(c, tx, "SELECT app.request_grant(@t, 'read', 'investigar chamado', 30, false)", ("t", Seed.TenantA));
            var grant = await Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_access_grant WHERE id = @i AND status = 'requested' AND scope = 'read'", ("i", id));
            var audit = await Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_audit_log WHERE metadata_safe->>'grantId' = @i::text AND action = 'grant.requested'", ("i", id));
            return (id, grant == 1, audit == 1);
        });
        Assert.True(hasGrant);
        Assert.True(hasAudit);

        // Persistiu (visível ao operador depois do commit).
        var persisted = await Db.InTxAsync(app, operatorContext, (c, tx) => Db.ScalarAsync<long>(c, tx, "SELECT count(*) FROM platform_access_grant WHERE id = @i", ("i", grantId)));
        Assert.Equal(1, persisted);
    }

    [Fact]
    public async Task Item7_request_grant_e_atomico_rollback_desfaz_grant_e_auditoria()
    {
        await using var app = db.AppSource(Route.Direct);
        Guid id;
        await using (var connection = await app.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await Catalog.Infrastructure.Persistence.TenantSession.ApplyAsync(connection, transaction, new TenantContext(null, Seed.Operator), CancellationToken.None);
            id = await Db.ScalarAsync<Guid>(connection, transaction, "SELECT app.request_grant(@t, 'read', 'x', 10, false)", ("t", Seed.TenantB));
            await transaction.RollbackAsync();
        }

        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT (SELECT count(*) FROM platform_access_grant WHERE id = @i) + (SELECT count(*) FROM platform_audit_log WHERE metadata_safe->>'grantId' = @i::text)");
        command.Parameters.AddWithValue("i", id);
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Item7_request_grant_recusa_quem_nao_e_operador_parametros_invalidos_e_tenant_inexistente()
    {
        await using var app = db.AppSource(Route.Direct);

        async Task<string?> StateAsync(Guid? user, Guid tenant, string scope, int minutes, bool emergency)
        {
            try
            {
                await Db.InTxAsync(app, new TenantContext(null, user), (c, tx) => Db.ExecAsync(c, tx,
                    "SELECT app.request_grant(@t, @s, 'motivo', @m, @e)", ("t", tenant), ("s", scope), ("m", minutes), ("e", emergency)));
                return null;
            }
            catch (PostgresException ex)
            {
                return ex.SqlState;
            }
        }

        Assert.Equal("CT002", await StateAsync(Seed.OwnerA, Seed.TenantA, "read", 30, false)); // owner não é operador
        Assert.Equal("CT002", await StateAsync(null, Seed.TenantA, "read", 30, false));
        Assert.Equal("CT003", await StateAsync(Seed.Operator, Seed.TenantA, "read", 241, false)); // > 4 h
        Assert.Equal("CT003", await StateAsync(Seed.Operator, Seed.TenantA, "write", 30, true)); // emergência write
        Assert.Equal("CT003", await StateAsync(Seed.Operator, Seed.TenantA, "read", 61, true)); // emergência > 1 h
        Assert.Equal("CT004", await StateAsync(Seed.Operator, Guid.NewGuid(), "read", 30, false));
        Assert.Null(await StateAsync(Seed.Operator, Seed.TenantA, "read", 60, true)); // emergência read 1 h: ok
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item7_INSERT_direto_em_platform_access_grant_por_catalog_app_falha(Route route)
    {
        await using var app = db.AppSource(route);
        var state = await Db.SqlStateAsync(app, new TenantContext(Seed.TenantA, Seed.Operator),
            "INSERT INTO platform_access_grant (tenant_id, operator_user_id, reason, scope, status, starts_at, expires_at) VALUES (@t, @o, 'direto', 'read', 'requested', now(), now() + interval '1 hour')",
            ("t", Seed.TenantA), ("o", Seed.Operator));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, state);
    }
}
