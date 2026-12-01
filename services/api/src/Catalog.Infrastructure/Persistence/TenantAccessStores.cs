using System.Data;
using Catalog.Application.Errors;
using Catalog.Application.Persistence;
using Catalog.Application.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Decisão de membership lida como <c>catalog_app</c> COM contexto (tenant + usuário da requisição, transação READ ONLY): a RLS vale
/// também aqui. Ativa só se membership E tenant estão <c>active</c>; inexistente, desativada, tenant suspenso/offboarding = negada.
/// </summary>
public sealed class NpgsqlMembershipSource(IServiceProvider services) : IMembershipSource
{
    public const string Sql = """
        SELECT m.role, (m.status = 'active' AND t.status = 'active')
          FROM tenant_membership m
          JOIN tenant t ON t.id = m.tenant_id
         WHERE m.tenant_id = @tenant_id AND m.user_id = @user_id
        """;

    public async Task<MembershipDecision> LoadAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        var dataSource = services.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.App);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await TenantSession.ApplyAsync(connection, transaction, new TenantContext(tenantId, userId, AccessMode.Read), cancellationToken).ConfigureAwait(false);
        MembershipDecision decision = MembershipDecision.Denied;
        await using (var command = new NpgsqlCommand(Sql, connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
            command.Parameters.Add(new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = userId });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.GetBoolean(1))
            {
                decision = new MembershipDecision(true, reader.GetString(0));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return decision;
    }
}

public sealed class UserTenantRow
{
    public Guid TenantId { get; set; }

    public string Slug { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public string Role { get; set; } = "";
}

/// <summary>Memberships ativas do PRÓPRIO usuário (contexto sem tenant: política <c>m_own</c>, transação READ ONLY).</summary>
public sealed class UserTenantDirectory(ITenantUnitOfWork uow, TenantDbContext db) : IUserTenantDirectory
{
    public const string ListSql = """
        SELECT t.id AS "TenantId", t.slug AS "Slug", t.display_name AS "DisplayName", m.role AS "Role"
          FROM tenant_membership m
          JOIN tenant t ON t.id = m.tenant_id
         WHERE m.user_id = @user_id AND m.status = 'active' AND t.status = 'active'
           AND (@tenant_id::uuid IS NULL OR t.id = @tenant_id)
         ORDER BY t.slug, t.id
        """;

    public async Task<IReadOnlyList<UserTenant>> ListActiveAsync(Guid userId, CancellationToken cancellationToken) =>
        await QueryAsync(userId, null, cancellationToken).ConfigureAwait(false);

    public async Task<UserTenant?> FindActiveAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken) =>
        (await QueryAsync(userId, tenantId, cancellationToken).ConfigureAwait(false)) is { Count: > 0 } found ? found[0] : null;

    private async Task<IReadOnlyList<UserTenant>> QueryAsync(Guid userId, Guid? tenantId, CancellationToken cancellationToken)
    {
        var rows = await uow.ExecuteAsync(
            new TenantContext(null, userId, AccessMode.Read),
            async ct => await db.Database.SqlQueryRaw<UserTenantRow>(
                    ListSql,
                    new NpgsqlParameter("user_id", NpgsqlDbType.Uuid) { Value = userId },
                    new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = (object?)tenantId ?? DBNull.Value })
                .ToListAsync(ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new UserTenant(r.TenantId, r.Slug, r.DisplayName, r.Role))];
    }
}

public sealed class MemberRow
{
    public Guid UserId { get; set; }

    public string Role { get; set; } = "";

    public string Status { get; set; } = "";

    public DateTimeOffset JoinedAt { get; set; }
}

public sealed class GuidRow
{
    public Guid Value { get; set; }
}

/// <summary>
/// Membros do tenant AUTENTICADO. Duas barreiras independentes (T15): o filtro da aplicação (<see cref="AppFilter"/>) e a RLS do
/// banco (<c>m_by_tenant</c>); cada uma, sozinha, já impede ler outro tenant (teste remove uma e depois a outra).
/// Invariante do último owner: os owners ativos são travados (<c>FOR UPDATE</c>, em ordem) ANTES de decidir, então duas remoções
/// simultâneas se serializam e a segunda enxerga o resultado da primeira.
/// </summary>
public sealed class MemberStore(ITenantUnitOfWork uow, TenantDbContext db, ITenantContextAccessor accessor, TenantChangeBroadcaster broadcaster) : IMemberStore
{
    /// <summary>Filtro da aplicação: o tenant vem do contexto autenticado, nunca da requisição.</summary>
    public const string AppFilter = "m.tenant_id = @tenant_id";

    private const string Columns = "m.user_id AS \"UserId\", m.role AS \"Role\", m.status AS \"Status\", m.created_at AS \"JoinedAt\"";

    public const string ListSql =
        "SELECT " + Columns + " FROM tenant_membership m WHERE " + AppFilter +
        " AND (@role::text IS NULL OR m.role = @role) AND (@status::text IS NULL OR m.status = @status)" +
        " AND (@after::uuid IS NULL OR m.user_id > @after) ORDER BY m.user_id LIMIT @take";

    public const string GetSql = "SELECT " + Columns + " FROM tenant_membership m WHERE " + AppFilter + " AND m.user_id = @user_id";

    /// <summary>
    /// Trava os owners ativos E o alvo numa UNICA instrução, em ordem global de user_id. Duas instruções (owners, depois alvo) davam
    /// deadlock real: a ordem de aquisição deixava de ser global quando o alvo era um não-owner ou mudava de papel no meio.
    /// </summary>
    private const string LockSql =
        "SELECT " + Columns + " FROM tenant_membership m WHERE " + AppFilter +
        " AND ((m.role = 'owner' AND m.status = 'active') OR m.user_id = @user_id) ORDER BY m.user_id FOR UPDATE";

    private static AuthenticatedTenant Context(ITenantContextAccessor accessor) =>
        accessor.Current ?? throw new TenantContextRequiredException();

    private static NpgsqlParameter Uuid(string name, Guid? value) => new(name, NpgsqlDbType.Uuid) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Text(string name, string? value) => new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    private static MemberView View(MemberRow row) => new(row.UserId, row.Role, row.Status, row.JoinedAt);

    public async Task<MemberPage> ListAsync(MemberQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = Context(accessor).TenantId;
        var rows = await uow.ExecuteAsync(
            AccessMode.Read,
            async ct => await db.Database.SqlQueryRaw<MemberRow>(
                    ListSql,
                    Uuid("tenant_id", tenant),
                    Text("role", query.Role),
                    Text("status", query.Status),
                    Uuid("after", query.After),
                    new NpgsqlParameter("take", NpgsqlDbType.Integer) { Value = query.Limit + 1 })
                .ToListAsync(ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        var page = rows.Take(query.Limit).Select(View).ToList();
        return new MemberPage(page, rows.Count > query.Limit ? page[^1].UserId : null);
    }

    public async Task<Result<MemberView>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var tenant = Context(accessor).TenantId;
        var rows = await uow.ExecuteAsync(
            AccessMode.Read,
            async ct => await db.Database.SqlQueryRaw<MemberRow>(GetSql, Uuid("tenant_id", tenant), Uuid("user_id", userId)).ToListAsync(ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        // Outro tenant e inexistente: mesma consulta, mesmo resultado vazio, mesmo erro.
        return rows.Count == 0 ? Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound)) : Result<MemberView>.Ok(View(rows[0]));
    }

    public async Task<Result> DeactivateAsync(Guid userId, string? traceId, CancellationToken cancellationToken)
    {
        var result = await ChangeAsync(userId, null, traceId, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? Result.Ok() : Result.Fail(result.Error!);
    }

    public Task<Result<MemberView>> ChangeRoleAsync(Guid userId, string newRole, string? traceId, CancellationToken cancellationToken)
    {
        if (!TenantRoles.IsValid(newRole))
        {
            throw new ArgumentOutOfRangeException(nameof(newRole));
        }

        return ChangeAsync(userId, newRole, traceId, cancellationToken);
    }

    /// <param name="newRole">Nulo = desativar a membership.</param>
    private async Task<Result<MemberView>> ChangeAsync(Guid userId, string? newRole, string? traceId, CancellationToken cancellationToken)
    {
        var actor = Context(accessor);
        var result = await uow.ExecuteAsync(
            AccessMode.Write,
            async ct =>
            {
                // 1) Uma instrução só trava owners ativos + alvo, em ordem global de user_id (sem deadlock). A segunda de duas operações
                //    concorrentes espera aqui e, ao prosseguir, reavalia o filtro: o owner que a primeira removeu já não aparece.
                var locked = await db.Database.SqlQueryRaw<MemberRow>(LockSql, Uuid("tenant_id", actor.TenantId), Uuid("user_id", userId)).ToListAsync(ct).ConfigureAwait(false);
                var owners = locked.Where(m => m is { Role: TenantRoles.Owner, Status: "active" }).Select(m => m.UserId).ToList();
                var targets = locked.Where(m => m.UserId == userId).ToList();
                if (targets.Count == 0)
                {
                    return Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                var target = targets[0];
                var targetIsActiveOwner = target is { Role: TenantRoles.Owner, Status: "active" };
                var losesOwnership = targetIsActiveOwner && (newRole is null || newRole != TenantRoles.Owner);
                if (losesOwnership && owners.Count <= 1)
                {
                    return Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.LastOwnerRequired));
                }

                // O ator ainda é owner ATIVO? (a decisão do middleware pode estar até 60 s velha)
                if (!owners.Contains(actor.UserId))
                {
                    return Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                if (target.Status != "active")
                {
                    // Membro já desativado: desativar de novo é idempotente; mudar o papel de quem não é membro ativo não existe.
                    return newRole is null ? Result<MemberView>.Ok(View(target)) : Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                if (newRole is not null && newRole == target.Role)
                {
                    return Result<MemberView>.Ok(View(target));
                }

                var sql = newRole is null
                    ? "UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @tenant_id AND user_id = @user_id"
                    : "UPDATE tenant_membership SET role = @role WHERE tenant_id = @tenant_id AND user_id = @user_id";
                var changed = await db.Database.ExecuteSqlRawAsync(
                    sql, [Uuid("tenant_id", actor.TenantId), Uuid("user_id", userId), Text("role", newRole)], ct).ConfigureAwait(false);
                if (changed != 1)
                {
                    return Result<MemberView>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));
                }

                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO audit_log (tenant_id, actor_user_id, actor_kind, action, entity_type, entity_id, trace_id) " +
                    "VALUES (@tenant_id, @actor, 'user', @action, 'tenant_membership', @entity, @trace)",
                    [
                        Uuid("tenant_id", actor.TenantId),
                        Uuid("actor", actor.UserId),
                        Text("action", newRole is null ? "member.deactivated" : "member.role_changed"),
                        Text("entity", userId.ToString()),
                        Text("trace", traceId),
                    ],
                    ct).ConfigureAwait(false);
                return Result<MemberView>.Ok(View(target) with { Role = newRole ?? target.Role, Status = newRole is null ? "disabled" : target.Status });
            },
            cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            broadcaster.PublishTenant(actor.TenantId); // imediato nesta instância, só deste tenant; as demais recebem o NOTIFY do trigger
        }

        return result;
    }
}
