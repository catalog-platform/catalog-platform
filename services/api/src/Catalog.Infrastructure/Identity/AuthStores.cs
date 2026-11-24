using Catalog.Application.Auth;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// <c>auth_lockout</c> como ÚNICA fonte de lockout, compartilhada entre instâncias. O registro de falha trava as linhas
/// (<c>FOR UPDATE</c>, em ordem fixa de chave) numa transação curta, então duas instâncias nunca perdem uma contagem nem se travam.
/// A mesma tabela guarda as chaves de identificador, de par (identificador + IP) e de 2º fator (hashes de espaços disjuntos).
/// </summary>
public sealed class NpgsqlLockoutStore([FromKeyedServices(Persistence.DatabaseConnectionNames.Auth)] NpgsqlDataSource authSource, TimeProvider time) : ILockoutStore
{
    public async Task<IReadOnlyList<LockoutState?>> GetAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        await using var command = authSource.CreateCommand(
            "SELECT identifier_hash, failed_count, locked_until, window_started_at, lock_level FROM auth_lockout WHERE identifier_hash = ANY(@keys)");
        command.Parameters.AddWithValue("keys", keys.ToArray());
        var found = new Dictionary<string, LockoutState>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                found[Convert.ToHexString(reader.GetFieldValue<byte[]>(0))] = Read(reader, 1);
            }
        }

        return [.. keys.Select(k => found.TryGetValue(Convert.ToHexString(k), out var state) ? state : null)];
    }

    public async Task<IReadOnlyList<FailureResult>> RegisterFailureAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked)> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var now = time.GetUtcNow();
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // 1) Trava TODAS as linhas, em ordem global de chave (duas transações com as mesmas chaves nunca se travam mutuamente).
        //    UMA instrução por chave: insere se não existe OU trava a existente (DO UPDATE toma o lock) e devolve o estado.
        var before = new LockoutState?[entries.Count];
        foreach (var index in Enumerable.Range(0, entries.Count).OrderBy(i => Convert.ToHexString(entries[i].Key), StringComparer.Ordinal))
        {
            await using var upsert = new NpgsqlCommand(
                "INSERT INTO auth_lockout (identifier_hash, failed_count, locked_until, window_started_at, lock_level) VALUES (@h, 0, NULL, @now, 0) "
                + "ON CONFLICT (identifier_hash) DO UPDATE SET identifier_hash = auth_lockout.identifier_hash "
                + "RETURNING failed_count, locked_until, window_started_at, lock_level",
                connection, transaction);
            upsert.Parameters.AddWithValue("h", entries[index].Key);
            upsert.Parameters.AddWithValue("now", now);
            await using var reader = await upsert.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var current = Read(reader, 0);
            // Linha recém-criada (0 falhas) conta como "sem estado": a primeira falha inicia a janela agora.
            before[index] = current.FailedCount == 0 && current.LockedUntil is null && current.Level == 0 ? null : current;
        }

        // 2) Decide com o estado de TODAS as chaves e grava.
        var results = new FailureResult[entries.Count];
        foreach (var index in Enumerable.Range(0, entries.Count).OrderBy(i => Convert.ToHexString(entries[i].Key), StringComparer.Ordinal))
        {
            var (key, rule, skipWhenOtherBlocked) = entries[index];
            var otherBlocked = Enumerable.Range(0, entries.Count).Any(i => i != index && LockoutPolicy.IsLocked(before[i], now));
            // Não soma, mas faz o MESMO UPDATE (com os valores atuais): mesmo número de consultas em todo caminho (T11).
            var skip = skipWhenOtherBlocked && otherBlocked;
            var next = skip ? before[index] ?? new LockoutState(0, null, now) : LockoutPolicy.RegisterFailure(before[index], now, rule);
            await using var update = new NpgsqlCommand(
                "UPDATE auth_lockout SET failed_count = @c, locked_until = @u, window_started_at = @w, lock_level = @l WHERE identifier_hash = @h", connection, transaction);
            update.Parameters.AddWithValue("c", next.FailedCount);
            update.Parameters.AddWithValue("u", (object?)next.LockedUntil ?? DBNull.Value);
            update.Parameters.AddWithValue("w", next.WindowStartedAt);
            update.Parameters.AddWithValue("l", next.Level);
            update.Parameters.AddWithValue("h", key);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            results[index] = new FailureResult(before[index], next);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return results;
    }

    public async Task RefundAsync(byte[] key, FailureResult reservation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(reservation);
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        LockoutState? current = null;
        await using (var select = new NpgsqlCommand(
            "SELECT failed_count, locked_until, window_started_at, lock_level FROM auth_lockout WHERE identifier_hash = @h FOR UPDATE", connection, transaction))
        {
            select.Parameters.AddWithValue("h", key);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                current = Read(reader, 0);
            }
        }

        if (current is not null)
        {
            if (current == reservation.After)
            {
                // Ninguém mexeu na linha desde a reserva: volta exatamente ao estado anterior (ou some, se não havia linha).
                await using var restore = reservation.Before is null
                    ? new NpgsqlCommand("DELETE FROM auth_lockout WHERE identifier_hash = @h", connection, transaction)
                    : new NpgsqlCommand("UPDATE auth_lockout SET failed_count = @c, locked_until = @u, window_started_at = @w, lock_level = @l WHERE identifier_hash = @h", connection, transaction);
                restore.Parameters.AddWithValue("h", key);
                if (reservation.Before is { } before)
                {
                    restore.Parameters.AddWithValue("c", before.FailedCount);
                    restore.Parameters.AddWithValue("u", (object?)before.LockedUntil ?? DBNull.Value);
                    restore.Parameters.AddWithValue("w", before.WindowStartedAt);
                    restore.Parameters.AddWithValue("l", before.Level);
                }

                await restore.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await using var decrement = new NpgsqlCommand("UPDATE auth_lockout SET failed_count = GREATEST(failed_count - 1, 0) WHERE identifier_hash = @h", connection, transaction);
                decrement.Parameters.AddWithValue("h", key);
                await decrement.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        // Mesma ordem de chave do registro: DELETE ... ANY(...) apagava em ordem de varredura e podia dar deadlock (40P01) com o registro.
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var key in keys.OrderBy(Convert.ToHexString, StringComparer.Ordinal))
        {
            await using var delete = new NpgsqlCommand("DELETE FROM auth_lockout WHERE identifier_hash = @h", connection, transaction);
            delete.Parameters.AddWithValue("h", key);
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LockoutState Read(NpgsqlDataReader reader, int offset) => new(
        reader.GetInt32(offset),
        reader.IsDBNull(offset + 1) ? null : reader.GetFieldValue<DateTimeOffset>(offset + 1),
        reader.GetFieldValue<DateTimeOffset>(offset + 2),
        reader.GetInt32(offset + 3));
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
