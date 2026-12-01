using Catalog.Application.Errors;
using Catalog.Application.Persistence;
using Catalog.Application.Platform;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Catalog.Infrastructure.Platform;

/// <summary>Base: transação como <c>catalog_app</c> com o contexto gravado por <see cref="TenantSession"/> (a RLS vale em tudo).</summary>
public abstract class PlatformStoreBase(IServiceProvider services)
{
    protected const string GrantColumns =
        "g.id, g.tenant_id, t.slug, g.scope, g.status, g.emergency, g.reason, g.starts_at, g.expires_at";

    protected async Task<T> InContextAsync<T>(TenantContext context, Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> work, CancellationToken cancellationToken)
    {
        var dataSource = services.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.App);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await TenantSession.ApplyAsync(connection, transaction, context, cancellationToken).ConfigureAwait(false);
        var result = await work(connection, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    protected static NpgsqlParameter Uuid(string name, Guid? value) => new(name, NpgsqlDbType.Uuid) { Value = (object?)value ?? DBNull.Value };

    protected static GrantView ReadGrant(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetString(6),
        r.GetFieldValue<DateTimeOffset>(7), r.GetFieldValue<DateTimeOffset>(8));

    protected static async Task<List<GrantView>> ReadGrantsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var list = new List<GrantView>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadGrant(reader));
        }

        return list;
    }
}

/// <summary>Grants do ponto de vista do operador: contexto SÓ com o usuário (sem tenant), políticas <c>g_operator</c> e funções definer estreitas.</summary>
public sealed class NpgsqlPlatformGrantStore(IServiceProvider services) : PlatformStoreBase(services), IPlatformGrantStore
{
    public Task<Result<GrantView>> RequestAsync(Guid operatorId, string tenantSlug, string scope, string reason, int minutes, bool emergency, EmergencyLimits limits, CancellationToken cancellationToken) =>
        InContextAsync(
            new TenantContext(null, operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                Guid? tenantId = null;
                await using (var find = new NpgsqlCommand("SELECT id FROM tenant WHERE lower(slug) = lower(@slug)", connection, transaction))
                {
                    find.Parameters.Add(new NpgsqlParameter("slug", NpgsqlDbType.Text) { Value = tenantSlug });
                    tenantId = await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as Guid?;
                }

                if (tenantId is null)
                {
                    return Result<GrantView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                Guid grantId;
                try
                {
                    await using var call = new NpgsqlCommand("SELECT app.request_grant(@t, @s, @r, @m, @e, @c, @po, @pt)", connection, transaction);
                    call.Parameters.Add(Uuid("t", tenantId));
                    call.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Text) { Value = scope });
                    call.Parameters.Add(new NpgsqlParameter("r", NpgsqlDbType.Text) { Value = reason });
                    call.Parameters.Add(new NpgsqlParameter("m", NpgsqlDbType.Integer) { Value = minutes });
                    call.Parameters.Add(new NpgsqlParameter("e", NpgsqlDbType.Boolean) { Value = emergency });
                    call.Parameters.Add(new NpgsqlParameter("c", NpgsqlDbType.Integer) { Value = limits.CooldownMinutes });
                    call.Parameters.Add(new NpgsqlParameter("po", NpgsqlDbType.Integer) { Value = limits.MaxPerOperatorPerDay });
                    call.Parameters.Add(new NpgsqlParameter("pt", NpgsqlDbType.Integer) { Value = limits.MaxPerTenantPerDay });
                    grantId = (Guid)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                }
                catch (PostgresException ex) when (ex.SqlState is "CT002" or "CT003" or "CT004" or "CT005" or "CT006")
                {
                    return Result<GrantView>.Fail(ErrorCatalog.Get(ex.SqlState switch
                    {
                        "CT002" => ErrorCodes.TenantAccessDenied,
                        "CT003" => ErrorCodes.ValidationFailed,
                        "CT005" or "CT006" => ErrorCodes.RateLimited, // cooldown pós-revogação / teto diário de emergências
                        _ => ErrorCodes.TenantNotFound,
                    }));
                }

                await using var read = new NpgsqlCommand($"SELECT {GrantColumns} FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.id = @id", connection, transaction);
                read.Parameters.Add(Uuid("id", grantId));
                return Result<GrantView>.Ok((await ReadGrantsAsync(read, cancellationToken).ConfigureAwait(false)).Single());
            },
            cancellationToken);

    public Task<GrantView?> GetOwnAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken) =>
        InContextAsync<GrantView?>(
            new TenantContext(null, operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    $"SELECT {GrantColumns} FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.id = @id AND g.operator_user_id = @u",
                    connection, transaction);
                command.Parameters.Add(Uuid("id", grantId));
                command.Parameters.Add(Uuid("u", operatorId));
                return (await ReadGrantsAsync(command, cancellationToken).ConfigureAwait(false)).SingleOrDefault();
            },
            cancellationToken);

    public Task<IReadOnlyList<GrantView>> ListOwnAsync(Guid operatorId, CancellationToken cancellationToken) =>
        InContextAsync<IReadOnlyList<GrantView>>(
            new TenantContext(null, operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    $"SELECT {GrantColumns} FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.operator_user_id = @u ORDER BY g.created_at DESC, g.id LIMIT 100",
                    connection, transaction);
                command.Parameters.Add(Uuid("u", operatorId));
                return await ReadGrantsAsync(command, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<bool> CancelAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken) =>
        InContextAsync(
            new TenantContext(null, operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                await using var call = new NpgsqlCommand("SELECT app.cancel_grant(@id)", connection, transaction);
                call.Parameters.Add(Uuid("id", grantId));
                return (bool)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            },
            cancellationToken);

    public Task<GrantAccess?> LoadForAccessAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken) =>
        InContextAsync(
            new TenantContext(null, operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT g.tenant_id, g.scope, g.status, g.starts_at, g.expires_at, (t.status = 'active') " +
                    "FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.id = @id AND g.operator_user_id = @u",
                    connection, transaction);
                command.Parameters.Add(Uuid("id", grantId));
                command.Parameters.Add(Uuid("u", operatorId));
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? new GrantAccess(grantId, reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4), reader.GetBoolean(5))
                    : null;
            },
            cancellationToken);

    public Task<IReadOnlyList<Guid>> OwnerIdsAsync(Guid operatorId, Guid tenantId, CancellationToken cancellationToken) =>
        InContextAsync<IReadOnlyList<Guid>>(
            new TenantContext(tenantId, operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT user_id FROM tenant_membership WHERE tenant_id = @t AND role = 'owner' AND status = 'active' ORDER BY user_id",
                    connection, transaction);
                command.Parameters.Add(Uuid("t", tenantId));
                var ids = new List<Guid>();
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    ids.Add(reader.GetGuid(0));
                }

                return ids;
            },
            cancellationToken);
}

/// <summary>Grants do ponto de vista do OWNER do tenant autenticado (RLS <c>g_tenant_sel</c> e <c>g_tenant_upd</c>; aprovador e transições no gatilho do banco).</summary>
public sealed class NpgsqlTenantGrantStore(IServiceProvider services, ITenantContextAccessor accessor) : PlatformStoreBase(services), ITenantGrantStore
{
    private AuthenticatedTenant Current => accessor.Current ?? throw new TenantContextRequiredException();

    public Task<IReadOnlyList<GrantView>> ListAsync(CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync<IReadOnlyList<GrantView>>(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    $"SELECT {GrantColumns} FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.tenant_id = @t ORDER BY g.created_at DESC, g.id LIMIT 100",
                    connection, transaction);
                command.Parameters.Add(Uuid("t", current.TenantId));
                return await ReadGrantsAsync(command, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    public Task<Result<GrantView>> ApproveAsync(Guid grantId, DateTimeOffset now, string? traceId, CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Write),
            async (connection, transaction) =>
            {
                // Só pedido normal (não emergência), ainda dentro da janela, DESTE tenant. O aprovador é o owner do contexto (gatilho confere).
                await using var update = new NpgsqlCommand(
                    "UPDATE platform_access_grant SET status = 'approved', approved_by_owner_id = @u " +
                    "WHERE id = @id AND tenant_id = @t AND status = 'requested' AND emergency = false AND expires_at > @now RETURNING id",
                    connection, transaction);
                update.Parameters.Add(Uuid("u", current.UserId));
                update.Parameters.Add(Uuid("id", grantId));
                update.Parameters.Add(Uuid("t", current.TenantId));
                update.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = now });
                if (await update.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
                {
                    return Result<GrantView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                await AuditAsync(connection, transaction, current, "grant.approved", grantId, traceId, cancellationToken).ConfigureAwait(false);
                await using var read = new NpgsqlCommand($"SELECT {GrantColumns} FROM platform_access_grant g JOIN tenant t ON t.id = g.tenant_id WHERE g.id = @id", connection, transaction);
                read.Parameters.Add(Uuid("id", grantId));
                return Result<GrantView>.Ok((await ReadGrantsAsync(read, cancellationToken).ConfigureAwait(false)).Single());
            },
            cancellationToken);
    }

    public Task<Result> RevokeAsync(Guid grantId, string? traceId, CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Write),
            async (connection, transaction) =>
            {
                await using var update = new NpgsqlCommand(
                    "UPDATE platform_access_grant SET status = 'revoked', revoked_at = now() " +
                    "WHERE id = @id AND tenant_id = @t AND status IN ('requested', 'approved') RETURNING id",
                    connection, transaction);
                update.Parameters.Add(Uuid("id", grantId));
                update.Parameters.Add(Uuid("t", current.TenantId));
                if (await update.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
                {
                    return Result.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                await AuditAsync(connection, transaction, current, "grant.revoked", grantId, traceId, cancellationToken).ConfigureAwait(false);
                return Result.Ok();
            },
            cancellationToken);
    }

    private static async Task AuditAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, AuthenticatedTenant actor, string action, Guid grantId, string? traceId, CancellationToken cancellationToken)
    {
        await using var insert = new NpgsqlCommand(
            "INSERT INTO audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id, trace_id) VALUES (@t, @u, 'user', @a, 'platform_access_grant', @e, @tr)",
            connection, transaction);
        insert.Parameters.Add(Uuid("t", actor.TenantId));
        insert.Parameters.Add(Uuid("u", actor.UserId));
        insert.Parameters.Add(new NpgsqlParameter("a", NpgsqlDbType.Text) { Value = action });
        insert.Parameters.Add(new NpgsqlParameter("e", NpgsqlDbType.Text) { Value = grantId.ToString() });
        insert.Parameters.Add(new NpgsqlParameter("tr", NpgsqlDbType.Text) { Value = (object?)traceId ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Auditoria do acesso de operador: transação PRÓPRIA, de escrita e já confirmada antes de o dado ser servido (a leitura é READ ONLY e não a bloqueia).</summary>
public sealed class NpgsqlOperatorAccessAuditor(IServiceProvider services, Microsoft.Extensions.Logging.ILogger<NpgsqlOperatorAccessAuditor> logger) : PlatformStoreBase(services), IOperatorAccessAuditor
{
    public async Task<bool> RecordAsync(Guid tenantId, Guid operatorId, Guid grantId, string scope, string route, string? traceId, CancellationToken cancellationToken)
    {
        try
        {
            await InContextAsync(
                new TenantContext(tenantId, operatorId, AccessMode.Write),
                async (connection, transaction) =>
                {
                    await using var insert = new NpgsqlCommand(
                        "INSERT INTO audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id, trace_id, metadata_safe) " +
                        "VALUES (@t, @u, 'operator', 'operator.access', 'platform_access_grant', @e, @tr, jsonb_build_object('scope', @s::text, 'route', @r::text))",
                        connection, transaction);
                    insert.Parameters.Add(Uuid("t", tenantId));
                    insert.Parameters.Add(Uuid("u", operatorId));
                    insert.Parameters.Add(new NpgsqlParameter("e", NpgsqlDbType.Text) { Value = grantId.ToString() });
                    insert.Parameters.Add(new NpgsqlParameter("tr", NpgsqlDbType.Text) { Value = (object?)traceId ?? DBNull.Value });
                    insert.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Text) { Value = scope });
                    insert.Parameters.Add(new NpgsqlParameter("r", NpgsqlDbType.Text) { Value = route });
                    await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // falha de auditoria = acesso negado (fail-closed); o motivo vai ao log só como tipo
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError("Auditoria de acesso de operador falhou ({ExceptionType}); acesso negado.", ex.GetType().Name);
            return false;
        }
    }
}
