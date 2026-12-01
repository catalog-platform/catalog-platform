using Catalog.Application.Errors;
using Catalog.Application.Persistence;
using Catalog.Application.Platform;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace Catalog.Infrastructure.Platform;

/// <summary>Mapeia o SQLSTATE das funções definer da migration 0008 para o catálogo de erros (sem eco de dado nem de mensagem do banco).</summary>
internal static class LifecycleErrors
{
    public static bool TryMap(PostgresException ex, out AppError error)
    {
        var code = ex.SqlState switch
        {
            "CT002" => ErrorCodes.TenantAccessDenied,
            "CT003" => ErrorCodes.ValidationFailed,
            "CT004" => ErrorCodes.TenantNotFound,
            "CT007" => ErrorCodes.Conflict,
            "CT008" => ErrorCodes.LimitReached,
            "CT012" => ErrorCodes.StateInvalid,
            _ => null,
        };
        error = code is null ? null! : ErrorCatalog.Get(code);
        return code is not null;
    }
}

/// <summary>
/// Ciclo de vida do tenant e domínios do ponto de vista do OPERADOR: contexto só com o usuário (sem tenant), escrita SÓ pelas funções definer
/// (<c>catalog_app</c> segue sem INSERT/UPDATE em <c>tenant</c> e <c>tenant_domain</c>). Cada função grava <c>platform_audit_log</c> na mesma transação;
/// o NOTIFY sai dos triggers da 0002, também na mesma transação.
/// </summary>
public sealed class NpgsqlPlatformTenantStore(IServiceProvider services) : PlatformStoreBase(services), IPlatformTenantStore
{
    private const string TenantColumns = "t.id, t.slug, t.display_name, t.status, t.created_at";
    private const string DomainColumns = "d.id, d.tenant_id, d.hostname, d.status, d.is_primary, d.verification_expires_at, d.verified_at";

    private static TenantContext Op(Guid operatorId, AccessMode mode) => new(null, operatorId, mode);

    private static TenantView ReadTenant(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateTimeOffset>(4));

    private static DomainView ReadDomain(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetBoolean(4),
        r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6));

    public Task<IReadOnlyList<TenantView>> ListAsync(Guid operatorId, CancellationToken cancellationToken) =>
        InContextAsync<IReadOnlyList<TenantView>>(
            Op(operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand($"SELECT {TenantColumns} FROM tenant t ORDER BY t.created_at DESC, t.id LIMIT 200", connection, transaction);
                var list = new List<TenantView>();
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    list.Add(ReadTenant(reader));
                }

                return list;
            },
            cancellationToken);

    private static async Task<TenantView> LoadTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT {TenantColumns} FROM tenant t WHERE t.id = @id", connection, transaction);
        command.Parameters.Add(Uuid("id", id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return ReadTenant(reader);
    }

    private static async Task<DomainView?> LoadDomainAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT {DomainColumns} FROM tenant_domain d WHERE d.id = @id", connection, transaction);
        command.Parameters.Add(Uuid("id", id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadDomain(reader) : null;
    }

    public Task<Result<TenantView>> CreateAsync(Guid operatorId, string slug, string displayName, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    await using var call = new NpgsqlCommand("SELECT app.create_tenant(@s, @n)", connection, transaction);
                    call.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Text) { Value = slug });
                    call.Parameters.Add(new NpgsqlParameter("n", NpgsqlDbType.Text) { Value = displayName });
                    var id = (Guid)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                    return Result<TenantView>.Ok(await LoadTenantAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false));
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<TenantView>.Fail(error);
                }
            },
            cancellationToken);

    public Task<Result<TenantView>> SetSuspendedAsync(Guid operatorId, Guid tenantId, bool suspend, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    await using var call = new NpgsqlCommand("SELECT app.set_tenant_status(@t, @s)", connection, transaction);
                    call.Parameters.Add(Uuid("t", tenantId));
                    call.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Boolean) { Value = suspend });
                    await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    return Result<TenantView>.Ok(await LoadTenantAsync(connection, transaction, tenantId, cancellationToken).ConfigureAwait(false));
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<TenantView>.Fail(error);
                }
            },
            cancellationToken);

    public Task<Result<Guid>> InviteFirstOwnerAsync(Guid operatorId, Guid tenantId, string emailNormalized, byte[] tokenHash, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    await using var call = new NpgsqlCommand("SELECT app.invite_first_owner(@t, @e, @h)", connection, transaction);
                    call.Parameters.Add(Uuid("t", tenantId));
                    call.Parameters.Add(new NpgsqlParameter("e", NpgsqlDbType.Text) { Value = emailNormalized });
                    call.Parameters.Add(new NpgsqlParameter("h", NpgsqlDbType.Bytea) { Value = tokenHash });
                    return Result<Guid>.Ok((Guid)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!);
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<Guid>.Fail(error);
                }
            },
            cancellationToken);

    public Task<IReadOnlyList<DomainView>> ListDomainsAsync(Guid operatorId, Guid tenantId, CancellationToken cancellationToken) =>
        InContextAsync<IReadOnlyList<DomainView>>(
            Op(operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    $"SELECT {DomainColumns} FROM tenant_domain d WHERE d.tenant_id = @t ORDER BY d.created_at DESC, d.id LIMIT 100", connection, transaction);
                command.Parameters.Add(Uuid("t", tenantId));
                var list = new List<DomainView>();
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    list.Add(ReadDomain(reader));
                }

                return list;
            },
            cancellationToken);

    public Task<Result<DomainView>> GetDomainAsync(Guid operatorId, Guid domainId, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Read),
            async (connection, transaction) =>
            {
                var domain = await LoadDomainAsync(connection, transaction, domainId, cancellationToken).ConfigureAwait(false);
                return domain is null ? Result<DomainView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound)) : Result<DomainView>.Ok(domain);
            },
            cancellationToken);

    public Task<Result<DomainView>> RegisterDomainAsync(Guid operatorId, Guid tenantId, string hostname, byte[] tokenHash, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    var id = await DomainCalls.RequestAsync(connection, transaction, tenantId, hostname, tokenHash, asOperator: true, cancellationToken).ConfigureAwait(false);
                    return Result<DomainView>.Ok((await LoadDomainAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false))!);
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<DomainView>.Fail(error);
                }
            },
            cancellationToken);

    public Task<Result<DomainVerificationOutcome>> VerifyDomainAsync(Guid operatorId, Guid domainId, byte[] tokenHash, bool primary, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    await using var call = new NpgsqlCommand("SELECT app.verify_domain(@d, @h, @p)", connection, transaction);
                    call.Parameters.Add(Uuid("d", domainId));
                    call.Parameters.Add(new NpgsqlParameter("h", NpgsqlDbType.Bytea) { Value = tokenHash });
                    call.Parameters.Add(new NpgsqlParameter("p", NpgsqlDbType.Boolean) { Value = primary });
                    var outcome = (string)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                    return Result<DomainVerificationOutcome>.Ok(outcome switch
                    {
                        "verified" => DomainVerificationOutcome.Verified,
                        "expired" => DomainVerificationOutcome.Expired,
                        _ => DomainVerificationOutcome.Mismatch,
                    });
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<DomainVerificationOutcome>.Fail(error);
                }
            },
            cancellationToken);

    public Task<Result> RemoveDomainAsync(Guid operatorId, Guid domainId, CancellationToken cancellationToken) =>
        InContextAsync(
            Op(operatorId, AccessMode.Write),
            async (connection, transaction) => await DomainCalls.RemoveAsync(connection, transaction, domainId, asOperator: true, cancellationToken).ConfigureAwait(false),
            cancellationToken);
}

internal static class DomainCalls
{
    public static async Task<Guid> RequestAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid tenantId, string hostname, byte[] tokenHash, bool asOperator, CancellationToken cancellationToken)
    {
        await using var call = new NpgsqlCommand("SELECT app.request_domain(@t, @h, @k, @o)", connection, transaction);
        call.Parameters.Add(new NpgsqlParameter("t", NpgsqlDbType.Uuid) { Value = tenantId });
        call.Parameters.Add(new NpgsqlParameter("h", NpgsqlDbType.Text) { Value = hostname });
        call.Parameters.Add(new NpgsqlParameter("k", NpgsqlDbType.Bytea) { Value = tokenHash });
        call.Parameters.Add(new NpgsqlParameter("o", NpgsqlDbType.Boolean) { Value = asOperator });
        return (Guid)(await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public static async Task<Result> RemoveAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid domainId, bool asOperator, CancellationToken cancellationToken)
    {
        try
        {
            await using var call = new NpgsqlCommand("SELECT app.remove_domain(@d, @o)", connection, transaction);
            call.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Uuid) { Value = domainId });
            call.Parameters.Add(new NpgsqlParameter("o", NpgsqlDbType.Boolean) { Value = asOperator });
            await call.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return Result.Ok();
        }
        catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
        {
            return Result.Fail(error);
        }
    }
}

/// <summary>
/// Domínios do ponto de vista do OWNER do tenant autenticado. <c>tenant_domain</c> não tem RLS (resolução pública por host), então o escopo vem do
/// <c>tenant_id</c> do CONTEXTO (nunca do cliente) na consulta e nas funções (que conferem owner ativo do tenant do domínio).
/// </summary>
public sealed class NpgsqlTenantDomainStore(IServiceProvider services, ITenantContextAccessor accessor) : PlatformStoreBase(services), ITenantDomainStore
{
    private AuthenticatedTenant Current => accessor.Current ?? throw new TenantContextRequiredException();

    public Task<IReadOnlyList<DomainView>> ListAsync(CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync<IReadOnlyList<DomainView>>(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Read),
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT d.id, d.tenant_id, d.hostname, d.status, d.is_primary, d.verification_expires_at, d.verified_at " +
                    "FROM tenant_domain d WHERE d.tenant_id = @t AND d.status <> 'removed' ORDER BY d.created_at DESC, d.id LIMIT 100",
                    connection, transaction);
                command.Parameters.Add(Uuid("t", current.TenantId));
                var list = new List<DomainView>();
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    list.Add(new DomainView(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetBoolean(4),
                        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)));
                }

                return list;
            },
            cancellationToken);
    }

    public Task<Result<DomainView>> RequestAsync(string hostname, byte[] tokenHash, CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Write),
            async (connection, transaction) =>
            {
                try
                {
                    var id = await DomainCalls.RequestAsync(connection, transaction, current.TenantId, hostname, tokenHash, asOperator: false, cancellationToken).ConfigureAwait(false);
                    await using var read = new NpgsqlCommand(
                        "SELECT d.id, d.tenant_id, d.hostname, d.status, d.is_primary, d.verification_expires_at, d.verified_at FROM tenant_domain d WHERE d.id = @id AND d.tenant_id = @t",
                        connection, transaction);
                    read.Parameters.Add(Uuid("id", id));
                    read.Parameters.Add(Uuid("t", current.TenantId));
                    await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                    return Result<DomainView>.Ok(new DomainView(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetBoolean(4),
                        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)));
                }
                catch (PostgresException ex) when (LifecycleErrors.TryMap(ex, out var error))
                {
                    return Result<DomainView>.Fail(error);
                }
            },
            cancellationToken);
    }

    public Task<Result> CancelAsync(Guid domainId, CancellationToken cancellationToken)
    {
        var current = Current;
        return InContextAsync(
            new TenantContext(current.TenantId, current.UserId, AccessMode.Write),
            async (connection, transaction) => await DomainCalls.RemoveAsync(connection, transaction, domainId, asOperator: false, cancellationToken).ConfigureAwait(false),
            cancellationToken);
    }
}
