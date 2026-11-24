using Catalog.Application.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// <c>auth_lockout</c> como ÚNICA fonte de lockout, compartilhada entre instâncias. O registro de falha trava a linha
/// (<c>FOR UPDATE</c>) numa transação curta, então duas instâncias nunca perdem uma contagem.
/// </summary>
public sealed class NpgsqlLockoutStore([FromKeyedServices(Persistence.DatabaseConnectionNames.Auth)] NpgsqlDataSource authSource, TimeProvider time, IOptions<AuthOptions> options) : ILockoutStore
{
    public async Task<LockoutState?> GetAsync(byte[] identifierHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identifierHash);
        await using var command = authSource.CreateCommand("SELECT failed_count, locked_until, window_started_at FROM auth_lockout WHERE identifier_hash = @h");
        command.Parameters.AddWithValue("h", identifierHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<LockoutState> RegisterFailureAsync(byte[] identifierHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identifierHash);
        var now = time.GetUtcNow();
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var insert = new NpgsqlCommand(
            "INSERT INTO auth_lockout (identifier_hash, failed_count, locked_until, window_started_at) VALUES (@h, 0, NULL, @now) ON CONFLICT (identifier_hash) DO NOTHING",
            connection, transaction))
        {
            insert.Parameters.AddWithValue("h", identifierHash);
            insert.Parameters.AddWithValue("now", now);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        LockoutState current;
        await using (var select = new NpgsqlCommand(
            "SELECT failed_count, locked_until, window_started_at FROM auth_lockout WHERE identifier_hash = @h FOR UPDATE", connection, transaction))
        {
            select.Parameters.AddWithValue("h", identifierHash);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            current = Read(reader);
        }

        var next = LockoutPolicy.RegisterFailure(current, now, options.Value.Lockout);
        await using (var update = new NpgsqlCommand(
            "UPDATE auth_lockout SET failed_count = @c, locked_until = @u, window_started_at = @w WHERE identifier_hash = @h", connection, transaction))
        {
            update.Parameters.AddWithValue("c", next.FailedCount);
            update.Parameters.AddWithValue("u", (object?)next.LockedUntil ?? DBNull.Value);
            update.Parameters.AddWithValue("w", next.WindowStartedAt);
            update.Parameters.AddWithValue("h", identifierHash);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return next;
    }

    public async Task ClearAsync(byte[] identifierHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identifierHash);
        await using var command = authSource.CreateCommand("DELETE FROM auth_lockout WHERE identifier_hash = @h");
        command.Parameters.AddWithValue("h", identifierHash);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LockoutState Read(NpgsqlDataReader reader) => new(
        reader.GetInt32(0),
        reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
        reader.GetFieldValue<DateTimeOffset>(2));
}

/// <summary><c>auth_event</c>: só <c>identifier_hash</c>, nunca e-mail, senha ou token. A hora vem do <see cref="TimeProvider"/>.</summary>
public sealed class NpgsqlAuthEventWriter([FromKeyedServices(Persistence.DatabaseConnectionNames.Auth)] NpgsqlDataSource authSource, TimeProvider time) : IAuthEventWriter
{
    public async Task WriteAsync(string kind, Guid? userId, byte[]? identifierHash, string? ip, string? traceId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        await using var command = authSource.CreateCommand(
            "INSERT INTO auth_event (at_utc, user_id, identifier_hash, kind, ip, trace_id) VALUES (@at, @user, @hash, @kind, @ip, @trace)");
        command.Parameters.AddWithValue("at", time.GetUtcNow());
        command.Parameters.AddWithValue("user", (object?)userId ?? DBNull.Value);
        command.Parameters.AddWithValue("hash", (object?)identifierHash ?? DBNull.Value);
        command.Parameters.AddWithValue("kind", kind);
        command.Parameters.AddWithValue("ip", (object?)ip ?? DBNull.Value);
        command.Parameters.AddWithValue("trace", (object?)traceId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
