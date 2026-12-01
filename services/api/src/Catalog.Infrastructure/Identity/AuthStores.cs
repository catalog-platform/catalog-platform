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
        var result = await DecideAsync([.. entries.Select(e => (e.Key, e.Rule, e.SkipWhenOtherBlocked, false))], credentialValid: false, cancellationToken).ConfigureAwait(false);
        return result.Results;
    }

    public Task<AttemptResult> AttemptAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked, bool ClearOnSuccess)> entries, bool credentialValid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return DecideAsync(entries, credentialValid, cancellationToken);
    }

    private async Task<AttemptResult> DecideAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked, bool ClearOnSuccess)> entries, bool credentialValid, CancellationToken cancellationToken)
    {
        // timestamptz tem 1 us e o relógio do .NET 100 ns: trunca para microssegundos, senão o estado em memória nunca bate com o do banco.
        var raw = time.GetUtcNow();
        var now = new DateTimeOffset(raw.Ticks - (raw.Ticks % 10), raw.Offset);
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // 1) Trava TODAS as linhas, em ordem global de chave (duas transações com as mesmas chaves nunca se travam mutuamente).
        //    UMA instrução por chave: insere se não existe OU trava a existente (DO UPDATE toma o lock) e devolve o estado.
        var before = new LockoutState?[entries.Count];
        var ordered = Enumerable.Range(0, entries.Count).OrderBy(i => Convert.ToHexString(entries[i].Key), StringComparer.Ordinal).ToArray();
        foreach (var index in ordered)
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

        var blocked = before.Any(state => LockoutPolicy.IsLocked(state, now));
        var accepted = credentialValid && !blocked;

        // 2) Decide com o estado de TODAS as chaves e grava (mesmas instruções em todo caminho de recusa: T11).
        var results = new FailureResult[entries.Count];
        foreach (var index in ordered)
        {
            var (key, rule, skipWhenOtherBlocked, clearOnSuccess) = entries[index];
            if (accepted)
            {
                // Aceita: nada soma. O par é apagado; a conta fica como está (login válido de outro IP não zera o orçamento do atacante).
                results[index] = new FailureResult(before[index], before[index] ?? new LockoutState(0, null, now));
                if (clearOnSuccess)
                {
                    await using var delete = new NpgsqlCommand("DELETE FROM auth_lockout WHERE identifier_hash = @h", connection, transaction);
                    delete.Parameters.AddWithValue("h", key);
                    await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                else if (before[index] is null)
                {
                    await using var drop = new NpgsqlCommand("DELETE FROM auth_lockout WHERE identifier_hash = @h", connection, transaction);
                    drop.Parameters.AddWithValue("h", key); // a linha só existia por causa deste upsert
                    await drop.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            // Não soma se outra chave do lote já estava bloqueada, mas faz o MESMO UPDATE (com os valores atuais).
            var otherBlocked = Enumerable.Range(0, entries.Count).Any(i => i != index && LockoutPolicy.IsLocked(before[i], now));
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
        return new AttemptResult(results, blocked, accepted);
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
