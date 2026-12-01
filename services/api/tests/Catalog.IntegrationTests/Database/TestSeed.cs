using System.Security.Cryptography;
using System.Text;
using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>
/// Dados de teste: tenants A e B com dados PARALELOS e parecidos (mesmos papéis, mesmas ações de auditoria, mesmo
/// e-mail convidado), para que um vazamento de escopo apareça como linha do outro tenant. Seeds rodam como
/// catalog_app COM contexto de tenant (ADR-0003 d) e como catalog_auth para identidade.
/// </summary>
public sealed class TestSeed
{
    public const string SeedAction = "seed.entry";
    public const string GuestEmail = "convidado@example.test";

    public Guid TenantA { get; } = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");

    public Guid TenantB { get; } = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    public Guid OwnerA { get; } = Guid.Parse("a1000000-0000-0000-0000-000000000001");

    public Guid EditorA { get; } = Guid.Parse("a1000000-0000-0000-0000-000000000002");

    public Guid OwnerB { get; } = Guid.Parse("b1000000-0000-0000-0000-000000000001");

    public Guid EditorB { get; } = Guid.Parse("b1000000-0000-0000-0000-000000000002");

    /// <summary>Editor em A e em B: "login lista só as próprias memberships".</summary>
    public Guid Multi { get; } = Guid.Parse("c1000000-0000-0000-0000-000000000001");

    public Guid Operator { get; } = Guid.Parse("d1000000-0000-0000-0000-000000000001");

    /// <summary>E-mail confirmado igual ao dos convites de A e de B.</summary>
    public Guid Guest { get; } = Guid.Parse("e1000000-0000-0000-0000-000000000001");

    public static byte[] TokenHash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static string TokenA => "seed-token-a";

    public static string TokenB => "seed-token-b";

    public static async Task<TestSeed> CreateAsync(DatabaseFixture db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var seed = new TestSeed();

        await using (var auth = db.Source("catalog_auth", Route.Direct))
        {
            foreach (var (id, email, role, confirmed) in new (Guid, string, string?, bool)[]
            {
                (seed.OwnerA, "dono-a@example.test", null, true),
                (seed.EditorA, "editor-a@example.test", null, true),
                (seed.OwnerB, "dono-b@example.test", null, true),
                (seed.EditorB, "editor-b@example.test", null, true),
                (seed.Multi, "multi@example.test", null, true),
                (seed.Operator, "operador@example.test", "operator", true),
                (seed.Guest, GuestEmail, null, true),
            })
            {
                await InsertUserAsync(auth, id, email, role, confirmed).ConfigureAwait(false);
            }
        }

        // I2: catalog_app nao escreve em tenant/tenant_domain; o seed usa o dono (catalog_migrator).
        await using (var migrator = db.Source("catalog_migrator", Route.Direct))
        {
            foreach (var (tenant, slug, name, domain) in new[]
        {
            (seed.TenantA, "loja-a", "Loja Exemplo", "loja-a.example.test"),
            (seed.TenantB, "loja-b", "Loja Exemplo", "loja-b.example.test"),
        })
        {
                await Exec(migrator, "INSERT INTO tenant (id, slug, display_name) VALUES (@id, @slug, @name)",
                    ("id", tenant), ("slug", slug), ("name", name)).ConfigureAwait(false);
                await Exec(migrator, "INSERT INTO tenant_domain (tenant_id, hostname, status, is_primary, verified_at) VALUES (@id, @host, 'verified', true, now())",
                    ("id", tenant), ("host", domain)).ConfigureAwait(false);
            }
        }

        await using var app = db.AppSource(Route.Direct);

        foreach (var (tenant, owner, editor, token) in new[]
        {
            (seed.TenantA, seed.OwnerA, seed.EditorA, TokenA),
            (seed.TenantB, seed.OwnerB, seed.EditorB, TokenB),
        })
        {
            var context = new TenantContext(tenant, owner);
            await Db.InTxAsync(app, context, async (c, tx) =>
            {
                await Db.ExecAsync(c, tx, "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'owner')", ("t", tenant), ("u", owner)).ConfigureAwait(false);
                await Db.ExecAsync(c, tx, "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", ("t", tenant), ("u", editor)).ConfigureAwait(false);
                await Db.ExecAsync(c, tx, "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", ("t", tenant), ("u", seed.Multi)).ConfigureAwait(false);
                for (var i = 1; i <= 3; i++)
                {
                    await Db.ExecAsync(c, tx,
                        "INSERT INTO audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id) VALUES (@t, @u, 'user', @a, 'seed', @e)",
                        ("t", tenant), ("u", owner), ("a", SeedAction), ("e", $"entity-{i}")).ConfigureAwait(false);
                }

                await Db.ExecAsync(c, tx,
                    "INSERT INTO tenant_invitation (tenant_id, email_normalized, role, token_hash, expires_at, invited_by) VALUES (@t, @e, 'editor', @h, now() + interval '72 hours', @u)",
                    ("t", tenant), ("e", GuestEmail), ("h", TokenHash(token)), ("u", owner)).ConfigureAwait(false);
                return 0;
            }).ConfigureAwait(false);
        }

        // Pedidos de grant só pela função (INSERT direto é negado ao catalog_app).
        foreach (var tenant in new[] { seed.TenantA, seed.TenantB })
        {
            await Db.InTxAsync(app, new TenantContext(null, seed.Operator), async (c, tx) =>
                await Db.ScalarAsync<Guid>(c, tx, "SELECT app.request_grant(@t, 'read', 'seed', 30, false)", ("t", tenant)).ConfigureAwait(false)).ConfigureAwait(false);
        }

        return seed;
    }

    public static async Task InsertUserAsync(NpgsqlDataSource auth, Guid id, string email, string? platformRole, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(auth);
        await Exec(auth,
            "INSERT INTO app_user (id, user_name, normalized_user_name, email, email_normalized, email_confirmed, platform_role) VALUES (@id, @e, @e, @e, @e, @c, @r)",
            ("id", id), ("e", email), ("c", confirmed), ("r", platformRole)).ConfigureAwait(false);
    }

    private static async Task Exec(NpgsqlDataSource source, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = source.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
