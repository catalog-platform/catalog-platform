using Catalog.Application.Auth;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// 2º fator no banco (papel <c>catalog_auth</c>). <c>app_user.totp_key_protected</c> guarda a chave PROTEGIDA (Data Protection);
/// <c>totp_last_step</c> é o último passo aceito (anti-reuso); <c>mfa_recovery_code</c> guarda só HMAC dos códigos. As flags
/// <c>two_factor_enabled</c> e o <c>SecurityStamp</c> ficam com o <c>UserManager</c> (EF), não aqui.
/// </summary>
public sealed class NpgsqlMfaStore([FromKeyedServices(Persistence.DatabaseConnectionNames.Auth)] NpgsqlDataSource authSource, TimeProvider time) : IMfaStore
{
    public async Task<MfaRecord?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var command = authSource.CreateCommand(
            "SELECT u.totp_key_protected, u.totp_last_step, (SELECT count(*) FROM mfa_recovery_code c WHERE c.user_id = u.id AND c.used_at IS NULL) FROM app_user u WHERE u.id = @id");
        command.Parameters.AddWithValue("id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new MfaRecord(
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            (int)reader.GetInt64(2));
    }

    public async Task<bool> SetPendingKeyAsync(Guid userId, string protectedKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedKey);
        await using var command = authSource.CreateCommand(
            "UPDATE app_user SET totp_key_protected = @k, totp_last_step = NULL WHERE id = @id AND two_factor_enabled = false");
        command.Parameters.AddWithValue("k", protectedKey);
        command.Parameters.AddWithValue("id", userId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> TryAdvanceStepAsync(Guid userId, long timeStep, CancellationToken cancellationToken)
    {
        await using var command = authSource.CreateCommand(
            "UPDATE app_user SET totp_last_step = @s WHERE id = @id AND totp_key_protected IS NOT NULL AND (totp_last_step IS NULL OR totp_last_step < @s)");
        command.Parameters.AddWithValue("s", timeStep);
        command.Parameters.AddWithValue("id", userId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task EnableAsync(Guid userId, long timeStep, IReadOnlyList<byte[]> recoveryHashes, CancellationToken cancellationToken)
    {
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var update = new NpgsqlCommand(
            "UPDATE app_user SET totp_last_step = @s WHERE id = @id AND totp_key_protected IS NOT NULL", connection, transaction))
        {
            update.Parameters.AddWithValue("s", timeStep);
            update.Parameters.AddWithValue("id", userId);
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException("Cadastro de 2º fator sem chave pendente.");
            }
        }

        await WriteCodesAsync(connection, transaction, userId, recoveryHashes, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ActivateAsync(Guid userId, string protectedKey, long timeStep, IReadOnlyList<byte[]> recoveryHashes, string newSecurityStamp, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedKey);
        ArgumentException.ThrowIfNullOrEmpty(newSecurityStamp);
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var update = new NpgsqlCommand("UPDATE app_user SET totp_key_protected = @k, totp_last_step = @s, two_factor_enabled = true, security_stamp = @st WHERE id = @id", connection, transaction))
        {
            update.Parameters.AddWithValue("k", protectedKey);
            update.Parameters.AddWithValue("s", timeStep);
            update.Parameters.AddWithValue("st", newSecurityStamp);
            update.Parameters.AddWithValue("id", userId);
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException("Usuário inexistente.");
            }
        }

        await WriteCodesAsync(connection, transaction, userId, recoveryHashes, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReplaceRecoveryCodesAsync(Guid userId, IReadOnlyList<byte[]> recoveryHashes, CancellationToken cancellationToken)
    {
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await WriteCodesAsync(connection, transaction, userId, recoveryHashes, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TryConsumeRecoveryAsync(Guid userId, byte[] recoveryHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recoveryHash);
        await using var command = authSource.CreateCommand(
            "UPDATE mfa_recovery_code SET used_at = @now WHERE user_id = @id AND code_hash = @h AND used_at IS NULL");
        command.Parameters.AddWithValue("now", time.GetUtcNow());
        command.Parameters.AddWithValue("id", userId);
        command.Parameters.AddWithValue("h", recoveryHash);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task ClearAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await authSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var update = new NpgsqlCommand("UPDATE app_user SET totp_key_protected = NULL, totp_last_step = NULL WHERE id = @id", connection, transaction))
        {
            update.Parameters.AddWithValue("id", userId);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var delete = new NpgsqlCommand("DELETE FROM mfa_recovery_code WHERE user_id = @id", connection, transaction))
        {
            delete.Parameters.AddWithValue("id", userId);
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteCodesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, IReadOnlyList<byte[]> hashes, CancellationToken cancellationToken)
    {
        await using (var delete = new NpgsqlCommand("DELETE FROM mfa_recovery_code WHERE user_id = @id", connection, transaction))
        {
            delete.Parameters.AddWithValue("id", userId);
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        foreach (var hash in hashes)
        {
            await using var insert = new NpgsqlCommand("INSERT INTO mfa_recovery_code (user_id, code_hash, created_at) VALUES (@id, @h, @now)", connection, transaction);
            insert.Parameters.AddWithValue("id", userId);
            insert.Parameters.AddWithValue("h", hash);
            insert.Parameters.AddWithValue("now", now);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
