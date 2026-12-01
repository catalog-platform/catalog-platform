using Npgsql;

namespace Catalog.Infrastructure.Persistence;

public sealed record DatabaseRoleInfo(string RoleName, bool IsSuperuser, bool BypassesRls, bool IsNeonSuperuserMember)
{
    /// <summary>Seguro = nenhum caminho que ignore RLS (ADR-0003 d, B1).</summary>
    public bool IsSafe => !IsSuperuser && !BypassesRls && !IsNeonSuperuserMember;

    public string Describe() =>
        $"papel '{RoleName}': rolsuper={IsSuperuser}, rolbypassrls={BypassesRls}, membro de neon_superuser={IsNeonSuperuserMember}";
}

/// <summary>Consulta o papel da conexão. O EXISTS evita erro em PostgreSQL sem o papel neon_superuser (Testcontainers, outro provedor).</summary>
public static class DatabaseRoleChecker
{
    // CASE garante que pg_has_role só é avaliado quando neon_superuser existe (a ordem de AND não é garantida).
    private const string Sql = """
        SELECT r.rolname::text,
               r.rolsuper,
               r.rolbypassrls,
               CASE WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'neon_superuser')
                    THEN pg_has_role(current_user, 'neon_superuser', 'member')
                    ELSE false END
          FROM pg_roles r
         WHERE r.rolname = current_user
        """;

    public static async Task<DatabaseRoleInfo> CheckAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var command = dataSource.CreateCommand(Sql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Papel atual não encontrado em pg_roles.");
        }

        return new DatabaseRoleInfo(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3));
    }
}
