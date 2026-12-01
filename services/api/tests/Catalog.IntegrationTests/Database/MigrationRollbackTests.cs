using Catalog.Infrastructure.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>Rollback da S1: o script reverso da 0001 é executado de verdade (banco próprio) e a 0001 reaplica depois.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MigrationRollbackTests(DatabaseFixture db)
{
    private static async Task<(long Tables, long Functions, long Policies)> CountsAsync(NpgsqlDataSource admin)
    {
        await using var command = admin.CreateCommand("""
            SELECT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'),
                   (SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'app'),
                   (SELECT count(*) FROM pg_policies)
            """);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    private static async Task<bool> HasAppUserPrivilegeAsync(NpgsqlDataSource admin)
    {
        await using var command = admin.CreateCommand("SELECT has_any_column_privilege('catalog_app', 'app_user', 'SELECT')");
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<bool> ExistsAsync(NpgsqlDataSource admin, string sql)
    {
        await using var command = admin.CreateCommand(sql);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<long> ScalarAsync(NpgsqlDataSource admin, string sql)
    {
        await using var command = admin.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Scripts_reversos_da_0008_0007_0006_0005_0004_0003_0002_e_0001_desfazem_em_ordem_e_a_migration_reaplica_limpa()
    {
        const string database = "catalog_rollback";
        await db.CreateDatabaseAsync(database);
        await db.BootstrapDatabaseAsync(database);
        var migrator = db.ConnectionString("catalog_migrator", Route.Direct, database: database);
        await using var admin = db.AdminSource(database);

        // 0001 sozinha (estado da S1).
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0001Tenancy.Id, CancellationToken.None);
        var s1 = await CountsAsync(admin);
        Assert.Equal(15L, s1.Tables);
        Assert.Equal(7L, s1.Functions); // 4 de contexto + accept_invitation + request_grant + grant_status_guard
        Assert.Equal(18L, s1.Policies);

        // 0002 (S2): +1 funcao (notify_tenant_changed), sem tabela nem politica nova.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0002PublicResolution.Id, CancellationToken.None);
        var s2 = await CountsAsync(admin);
        Assert.Equal((15L, 8L, 18L), s2);
        Assert.Equal(5L, await ScalarAsync(admin, "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg%notify%' AND NOT tgisinternal"));
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'tenant' AND column_name = 'publication_version'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'auth_lockout' AND column_name = 'window_started_at'"));

        // 0003 (S3): so uma coluna e CHECKs; nenhuma tabela, funcao ou politica nova.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0003AuthSession.Id, CancellationToken.None);
        var s3 = await CountsAsync(admin);
        Assert.Equal(s2, s3);
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'auth_lockout' AND column_name = 'window_started_at'"));
        Assert.Equal(3L, await ScalarAsync(admin, "SELECT count(*) FROM pg_constraint WHERE conname IN ('ck_auth_lockout_hash_len','ck_auth_lockout_count','ck_auth_event_hash_len')"));

        // 0004 (S4): +1 funcao (is_platform_operator), mesmas tabelas e mesmo numero de politicas (m_own e p_sel recriadas); +2 triggers de NOTIFY.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0004TenantContext.Id, CancellationToken.None);
        var up = await CountsAsync(admin);
        Assert.Equal((15L, 9L, 18L), up);
        Assert.Equal(7L, await ScalarAsync(admin, "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg%notify%' AND NOT tgisinternal"));
        Assert.False(await HasAppUserPrivilegeAsync(admin));
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM pg_policies WHERE policyname = 'm_own' AND qual LIKE '%current_tenant_id%'"));

        // 0005 (S5a): +1 tabela (mfa_recovery_code), 2 colunas novas, nenhuma funcao nem politica nova, nenhum GRANT a catalog_app.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0005ResetMfa.Id, CancellationToken.None);
        var up5 = await CountsAsync(admin);
        Assert.Equal((16L, 9L, 18L), up5);
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'app_user' AND column_name = 'totp_last_step'"));
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'auth_lockout' AND column_name = 'lock_level'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.role_table_grants WHERE grantee = 'catalog_app' AND table_name = 'mfa_recovery_code'"));
        Assert.Equal(4L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.role_table_grants WHERE grantee = 'catalog_auth' AND table_name = 'mfa_recovery_code'"));

        // Reverso da 0005 isolado: volta exatamente ao estado da S4 e reaplica.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0004TenantContext.Id, CancellationToken.None);
        Assert.Equal(up, await CountsAsync(admin));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'app_user' AND column_name = 'totp_last_step'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'auth_lockout' AND column_name = 'lock_level'"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0005ResetMfa.Id, CancellationToken.None);
        Assert.Equal(up5, await CountsAsync(admin));

        // 0006 (S5b): +1 funcao (cancel_grant) e +1 politica (d_grant_upd do definer); catalog_app so ganha EXECUTE nela, nenhum UPDATE direto novo.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0006PlatformGrants.Id, CancellationToken.None);
        var up6 = await CountsAsync(admin);
        Assert.Equal((16L, 10L, 19L), up6);
        Assert.True(await ExistsAsync(admin, "SELECT has_function_privilege('catalog_app', 'app.cancel_grant(uuid)', 'EXECUTE')"));
        Assert.False(await ExistsAsync(admin, "SELECT has_function_privilege('public', 'app.cancel_grant(uuid)', 'EXECUTE')"));
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM pg_policies WHERE policyname = 'd_grant_upd'"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0005ResetMfa.Id, CancellationToken.None);
        Assert.Equal(up5, await CountsAsync(admin)); // reverso da 0006 isolado: volta exatamente ao estado da S5a
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_policies WHERE policyname = 'd_grant_upd'"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0006PlatformGrants.Id, CancellationToken.None);
        Assert.Equal(up6, await CountsAsync(admin));
        Assert.True(await ExistsAsync(admin, "SELECT has_function_privilege('catalog_app', 'app.request_grant(uuid,text,text,integer,boolean)', 'EXECUTE')"));

        // 0007 (S5b, revisao #46): request_grant ganha 3 parametros com DEFAULT (mesmo numero de funcoes); o reverso restaura a assinatura da 0001.
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0007EmergencyLimits.Id, CancellationToken.None);
        Assert.Equal(up6, await CountsAsync(admin));
        Assert.True(await ExistsAsync(admin, "SELECT has_function_privilege('catalog_app', 'app.request_grant(uuid,text,text,integer,boolean,integer,integer,integer)', 'EXECUTE')"));
        Assert.False(await ExistsAsync(admin, "SELECT has_function_privilege('public', 'app.request_grant(uuid,text,text,integer,boolean,integer,integer,integer)', 'EXECUTE')"));
        Assert.False(await ExistsAsync(admin, "SELECT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'app' AND p.proname = 'request_grant' AND p.pronargs = 5)"));
        Assert.True(await ExistsAsync(admin, "SELECT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace JOIN pg_roles r ON r.oid = p.proowner WHERE n.nspname = 'app' AND p.proname = 'request_grant' AND p.prosecdef AND r.rolname = 'catalog_definer')"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0006PlatformGrants.Id, CancellationToken.None);
        Assert.Equal(up6, await CountsAsync(admin));
        Assert.False(await ExistsAsync(admin, "SELECT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'app' AND p.proname = 'request_grant' AND p.pronargs = 8)"));
        Assert.False(await ExistsAsync(admin, "SELECT has_function_privilege('public', 'app.request_grant(uuid,text,text,integer,boolean)', 'EXECUTE')"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0007EmergencyLimits.Id, CancellationToken.None);
        Assert.Equal(up6, await CountsAsync(admin));

        // 0008 (S5c): +7 funcoes (platform_actor e 6 de ciclo de vida) e +2 politicas do definer; catalog_app ganha so EXECUTE nelas e NENHUM INSERT/UPDATE em tenant/tenant_domain.
        await DatabaseMigrator.MigrateAsync(migrator, null, CancellationToken.None);
        var up8 = await CountsAsync(admin);
        Assert.Equal((16L, 17L, 21L), up8);
        foreach (var fn in new[] { "create_tenant(text,text)", "set_tenant_status(uuid,boolean)", "invite_first_owner(uuid,text,bytea)", "request_domain(uuid,text,bytea,boolean)", "verify_domain(uuid,bytea,boolean)", "remove_domain(uuid,boolean)" })
        {
            Assert.True(await ExistsAsync(admin, $"SELECT has_function_privilege('catalog_app', 'app.{fn}', 'EXECUTE')"));
            Assert.False(await ExistsAsync(admin, $"SELECT has_function_privilege('public', 'app.{fn}', 'EXECUTE')"));
        }

        Assert.False(await ExistsAsync(admin, "SELECT has_function_privilege('catalog_app', 'app.platform_actor()', 'EXECUTE')")); // helper interno
        Assert.False(await ExistsAsync(admin, "SELECT has_table_privilege('catalog_app', 'tenant', 'INSERT') OR has_table_privilege('catalog_app', 'tenant', 'UPDATE') OR has_table_privilege('catalog_app', 'tenant_domain', 'INSERT') OR has_table_privilege('catalog_app', 'tenant_domain', 'UPDATE') OR has_table_privilege('catalog_app', 'tenant_domain', 'DELETE')"));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0007EmergencyLimits.Id, CancellationToken.None);
        Assert.Equal(up6, await CountsAsync(admin)); // reverso da 0008 isolado: volta exatamente ao estado da 0007
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_policies WHERE policyname IN ('d_inv_ins', 'd_inv_pending')"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.column_privileges WHERE grantee = 'catalog_definer' AND table_name = 'tenant' AND privilege_type IN ('INSERT', 'UPDATE')"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.table_privileges WHERE grantee = 'catalog_definer' AND table_name = 'tenant_domain'"));
        await DatabaseMigrator.MigrateAsync(migrator, null, CancellationToken.None);
        Assert.Equal(up8, await CountsAsync(admin));
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0004TenantContext.Id, CancellationToken.None);

        // Reverso da 0004 isolado: volta exatamente ao estado da S3 (grants de app_user, m_own, p_sel, accept_invitation e NOTIFY restaurados).
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0003AuthSession.Id, CancellationToken.None);
        Assert.Equal(s3, await CountsAsync(admin));
        Assert.True(await HasAppUserPrivilegeAsync(admin));
        Assert.Equal(5L, await ScalarAsync(admin, "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg%notify%' AND NOT tgisinternal"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_policies WHERE policyname = 'm_own' AND qual LIKE '%current_tenant_id%'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_proc WHERE proname = 'accept_invitation' AND prosrc LIKE '%t.status%'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.column_privileges WHERE grantee = 'catalog_definer' AND table_name = 'tenant'"));

        // Reaplica a 0004 sobre o estado revertido (reversivel nos dois sentidos).
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0004TenantContext.Id, CancellationToken.None);
        Assert.Equal(up, await CountsAsync(admin));
        Assert.Equal(1L, await ScalarAsync(admin, "SELECT count(*) FROM pg_proc WHERE proname = 'accept_invitation' AND prosrc LIKE '%t.status%'"));

        // Reverso da 0003 isolado: volta exatamente ao estado da S2 (nada da 0001/0002 foi tocado).
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0002PublicResolution.Id, CancellationToken.None);
        Assert.Equal(s2, await CountsAsync(admin));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'auth_lockout' AND column_name = 'window_started_at'"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_constraint WHERE conname IN ('ck_auth_lockout_hash_len','ck_auth_lockout_count','ck_auth_event_hash_len')"));
        Assert.Equal(5L, await ScalarAsync(admin, "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg%notify%' AND NOT tgisinternal"));

        // Reverso da 0002 isolado: volta exatamente ao estado da S1 (nada da 0001 foi tocado).
        await DatabaseMigrator.MigrateAsync(migrator, Catalog.Infrastructure.Persistence.Migrations.M0001Tenancy.Id, CancellationToken.None);
        Assert.Equal(s1, await CountsAsync(admin));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg%notify%' AND NOT tgisinternal"));
        Assert.Equal(0L, await ScalarAsync(admin, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'tenant' AND column_name = 'publication_version'"));

        // Reverso total e reaplicacao limpa.
        await DatabaseMigrator.MigrateAsync(migrator, "0", CancellationToken.None);
        Assert.Equal((0L, 0L, 0L), await CountsAsync(admin));

        await DatabaseMigrator.MigrateAsync(migrator, null, CancellationToken.None);
        Assert.Equal(up8, await CountsAsync(admin));
    }
}
