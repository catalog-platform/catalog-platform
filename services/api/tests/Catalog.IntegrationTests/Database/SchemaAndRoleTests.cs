using Catalog.Infrastructure.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S1 item 3 (arquitetura/RLS) e item 4 (papéis seguros).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SchemaAndRoleTests(DatabaseFixture db)
{
    private sealed record TableRls(string Name, bool Enabled, bool Forced, long Policies, bool HasTenantId);

    private async Task<List<TableRls>> LoadAsync()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("""
            SELECT c.relname::text, c.relrowsecurity, c.relforcerowsecurity,
                   (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid),
                   EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
              FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
            """);
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<TableRls>();
        while (await reader.ReadAsync())
        {
            list.Add(new TableRls(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetInt64(3), reader.GetBoolean(4)));
        }

        return list;
    }

    // ---- Item 3
    [Fact]
    public async Task Item3_toda_tabela_com_tenant_id_fora_da_allowlist_tem_ENABLE_FORCE_e_politica()
    {
        var tables = await LoadAsync();

        var tenantTables = tables.Where(t => t.HasTenantId && !RlsExemptTables.Names.Contains(t.Name)).ToList();
        // Não vacuoso: as tabelas de tenant conhecidas têm de aparecer.
        foreach (var expected in new[] { "tenant_membership", "tenant_invitation", "platform_access_grant", "audit_log" })
        {
            Assert.Contains(tenantTables, t => t.Name == expected);
        }

        foreach (var table in tenantTables)
        {
            Assert.True(table.Enabled, $"{table.Name}: relrowsecurity desligado");
            Assert.True(table.Forced, $"{table.Name}: relforcerowsecurity desligado (FORCE RLS)");
            Assert.True(table.Policies >= 1, $"{table.Name}: sem política");
        }
    }

    [Fact]
    public async Task Item3_toda_tabela_ou_tem_RLS_forcada_ou_esta_na_allowlist_e_a_allowlist_nao_tem_sobra()
    {
        var tables = await LoadAsync();
        var names = tables.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var table in tables.Where(t => !RlsExemptTables.Names.Contains(t.Name)))
        {
            Assert.True(table.Enabled && table.Forced && table.Policies >= 1, $"{table.Name}: tabela nova sem RLS e fora da allowlist");
        }

        foreach (var exempt in RlsExemptTables.Names)
        {
            Assert.Contains(exempt, names);
        }

        // platform_audit_log não tem tenant_id mas tem política própria (ADR d): também ENABLE + FORCE.
        var platformAudit = tables.Single(t => t.Name == "platform_audit_log");
        Assert.True(platformAudit.Enabled && platformAudit.Forced && platformAudit.Policies >= 1);
    }

    [Fact]
    public async Task Item3_FORCE_vale_ate_para_o_dono_catalog_migrator_sem_politica_ve_zero_linhas()
    {
        await using var migrator = db.Source("catalog_migrator", Route.Direct);
        foreach (var table in new[] { "tenant_membership", "audit_log", "tenant_invitation", "platform_access_grant" })
        {
            await using var command = migrator.CreateCommand($"SELECT count(*) FROM {table}");
            Assert.Equal(0L, await command.ExecuteScalarAsync());
        }
    }

    // ---- Item 4
    [Theory]
    [InlineData("catalog_app")]
    [InlineData("catalog_auth")]
    public async Task Item4_conexoes_runtime_nao_sao_superusuario_nem_BYPASSRLS(string role)
    {
        foreach (var route in new[] { Route.Direct, Route.PgBouncer })
        {
            await using var source = db.Source(role, route);
            var info = await DatabaseRoleChecker.CheckAsync(source, CancellationToken.None);
            Assert.Equal(role, info.RoleName);
            Assert.False(info.IsSuperuser);
            Assert.False(info.BypassesRls);
            Assert.False(info.IsNeonSuperuserMember);
            Assert.True(info.IsSafe);
        }
    }

    [Fact]
    public async Task Item4_a_conexao_que_o_runtime_usa_nos_testes_nao_e_superusuario()
    {
        // O usuário padrão do contêiner (postgres) é superusuário e prova nada sobre RLS (R2).
        await using var source = db.AppSource(Route.Direct);
        var info = await DatabaseRoleChecker.CheckAsync(source, CancellationToken.None);
        Assert.True(info.IsSafe, info.Describe());

        await using var admin = db.AdminSource();
        Assert.False((await DatabaseRoleChecker.CheckAsync(admin, CancellationToken.None)).IsSafe);
    }

    [Fact]
    public async Task Item4_papeis_do_bootstrap_nao_tem_BYPASSRLS_nem_superuser_e_os_NOLOGIN_nao_logam()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(
            "SELECT rolname::text, rolsuper, rolbypassrls, rolcanlogin, rolinherit FROM pg_roles WHERE rolname LIKE 'catalog\\_%' ORDER BY 1");
        await using var reader = await command.ExecuteReaderAsync();
        var roles = new Dictionary<string, bool>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            Assert.False(reader.GetBoolean(1), $"{reader.GetString(0)} superuser");
            Assert.False(reader.GetBoolean(2), $"{reader.GetString(0)} bypassrls");
            Assert.False(reader.GetBoolean(4), $"{reader.GetString(0)} inherit");
            roles[reader.GetString(0)] = reader.GetBoolean(3);
        }

        Assert.Equal(
            new Dictionary<string, bool>
            {
                ["catalog_app"] = true,
                ["catalog_auth"] = true,
                ["catalog_definer"] = false,
                ["catalog_migrator"] = true,
                ["catalog_retention"] = false,
            },
            roles);
    }

    // ---- Item 7b
    [Fact]
    public async Task Item7b_catalog_auth_nao_tem_nenhum_GRANT_em_tabela_de_tenant_ou_tenancy()
    {
        var tables = await LoadAsync();
        var forbidden = tables
            .Where(t => t.HasTenantId || t.Name is "tenant" or "tenant_domain" or "tenant_membership" or "tenant_invitation"
                or "platform_access_grant" or "platform_audit_log" or "audit_log" or "service_client")
            .Select(t => t.Name)
            .ToList();
        Assert.Contains("tenant_membership", forbidden);
        Assert.Contains("audit_log", forbidden);

        await using var admin = db.AdminSource();
        foreach (var table in forbidden)
        {
            await using var command = admin.CreateCommand($"""
                SELECT has_any_column_privilege('catalog_auth', '{table}', 'SELECT')
                    OR has_any_column_privilege('catalog_auth', '{table}', 'INSERT')
                    OR has_any_column_privilege('catalog_auth', '{table}', 'UPDATE')
                    OR has_any_column_privilege('catalog_auth', '{table}', 'REFERENCES')
                    OR has_table_privilege('catalog_auth', '{table}', 'DELETE')
                    OR has_table_privilege('catalog_auth', '{table}', 'TRUNCATE')
                    OR has_table_privilege('catalog_auth', '{table}', 'TRIGGER')
                """);
            Assert.False((bool)(await command.ExecuteScalarAsync())!, $"catalog_auth tem privilégio em {table}");
        }

        // Pela visão do padrão SQL (role_table_grants): só tabelas de identidade/auth.
        await using var grants = admin.CreateCommand("SELECT DISTINCT table_name::text FROM information_schema.role_table_grants WHERE grantee = 'catalog_auth' AND table_schema = 'public'");
        await using var reader = await grants.ExecuteReaderAsync();
        var granted = new List<string>();
        while (await reader.ReadAsync())
        {
            granted.Add(reader.GetString(0));
        }

        Assert.Empty(granted.Intersect(forbidden));
        Assert.Contains("app_user", granted); // não vacuoso
    }

    [Fact]
    public async Task Item7b_catalog_auth_nao_executa_as_funcoes_definer()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("""
            SELECT has_function_privilege('catalog_auth', 'app.accept_invitation(bytea)', 'EXECUTE'),
                   has_function_privilege('catalog_auth', 'app.request_grant(uuid,text,text,integer,boolean,integer,integer,integer)', 'EXECUTE'),
                   has_function_privilege('catalog_app',  'app.accept_invitation(bytea)', 'EXECUTE'),
                   has_function_privilege('catalog_app',  'app.request_grant(uuid,text,text,integer,boolean,integer,integer,integer)', 'EXECUTE')
            """);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(reader.GetBoolean(0));
        Assert.False(reader.GetBoolean(1));
        Assert.True(reader.GetBoolean(2));
        Assert.True(reader.GetBoolean(3));
    }
}
