using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>Auxiliares de teste sobre Npgsql cru: usam o MESMO <see cref="TenantSession"/> do código de produção.</summary>
internal static class Db
{
    /// <summary>Abre conexão, transação, grava o contexto (se houver) e roda o trabalho. Exceção = rollback.</summary>
    public static async Task<T> InTxAsync<T>(NpgsqlDataSource source, TenantContext? context, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> work)
    {
        await using var connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
        if (context is not null)
        {
            await TenantSession.ApplyAsync(connection, transaction, context, CancellationToken.None).ConfigureAwait(false);
        }

        var result = await work(connection, transaction).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return result;
    }

    public static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    public static async Task<int> ExecAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    public static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        var value = await command.ExecuteScalarAsync().ConfigureAwait(false);
        return value is null or DBNull ? default! : (T)value;
    }

    public static async Task<List<T>> ColumnAsync<T>(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var list = new List<T>();
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            list.Add(reader.GetFieldValue<T>(0));
        }

        return list;
    }

    /// <summary>Roda o SQL numa transação com contexto e devolve o SQLSTATE do erro (ou null se passou).</summary>
    public static async Task<string?> SqlStateAsync(NpgsqlDataSource source, TenantContext? context, string sql, params (string Name, object? Value)[] parameters)
    {
        try
        {
            await InTxAsync(source, context, (c, tx) => ExecAsync(c, tx, sql, parameters)).ConfigureAwait(false);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
    }
}
