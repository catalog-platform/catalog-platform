using Catalog.Application.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Grava o contexto de tenant NA transação aberta: <c>set_config(..., true)</c> (is_local = true) x3, precedido de
/// <c>SET TRANSACTION READ ONLY</c> quando o modo é leitura. Num único envio ao servidor. Parâmetro tipado, nunca concatenado.
/// </summary>
public static class TenantSession
{
    /// <summary>is_local = true: o valor morre com a transação (não vaza pelo pool do Npgsql nem pelo PgBouncer).</summary>
    public const string SetConfigSql =
        "SELECT set_config('app.tenant_id', COALESCE(@tenant_id::text, ''), true), " +
        "set_config('app.user_id', COALESCE(@user_id::text, ''), true), " +
        "set_config('app.access_mode', @access_mode, true)";

    public const string ReadOnlySql = "SET TRANSACTION READ ONLY; ";

    public static async Task ApplyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, TenantContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(context);

        var sql = (context.Mode == AccessMode.Read ? ReadOnlySql : string.Empty) + SetConfigSql;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = (object?)context.TenantId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = (object?)context.UserId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("access_mode", NpgsqlDbType.Text) { Value = context.Mode == AccessMode.Read ? "read" : "write" });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
