using System.Globalization;
using Asp.Versioning;
using Catalog.Api.Http;
using Catalog.Application.Errors;
using Catalog.Application.Tenants;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Membros do tenant ATIVO da sessão (ADR-0003 b). O tenant nunca é parâmetro: <c>tenantId</c> em rota, query, corpo ou
/// <c>X-Tenant-Id</c> não existe no contrato e é ignorado. Resposta sem e-mail, hash nem dado de outro tenant.
/// </summary>
public static class TenantMemberEndpoints
{
    public const string Prefix = "/api/v1/tenant/members";
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public static IEndpointRouteBuilder MapTenantMemberEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.NewVersionedApi("Tenant")
            .MapGroup(Prefix)
            .HasApiVersion(new ApiVersion(1, 0))
            .WithTags("Tenant");

        group.MapGet("/", List)
            .RequireTenantPermission(Permissions.MembersRead)
            .WithName("ListTenantMembers")
            .WithSummary("Lista os membros do tenant ativo da sessão (paginação por cursor, filtros por papel e estado).")
            .WithDescription("Padrão 50, máximo 200 por página. O cursor é o `nextCursor` da página anterior. O tenant vem da sessão; `tenantId` é ignorado. "
                + "Sem tenant ativo, membership desativada ou tenant suspenso: 404 TENANT_NOT_FOUND.")
            .Produces<MemberListResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType);

        group.MapGet("/{userId}", Get)
            .RequireTenantPermission(Permissions.MembersRead)
            .WithName("GetTenantMember")
            .WithSummary("Um membro do tenant ativo.")
            .WithDescription("Usuário de outro tenant e usuário inexistente devolvem o MESMO 404 TENANT_NOT_FOUND (status, corpo e cabeçalhos).")
            .Produces<MemberResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType);

        group.MapDelete("/{userId}", Deactivate)
            .RequireTenantPermission(Permissions.MembersManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("DeactivateTenantMember")
            .WithSummary("Desativa a membership (só proprietário; exige reautenticação recente). O último proprietário não sai.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType);

        group.MapPut("/{userId}/role", ChangeRole)
            .RequireTenantPermission(Permissions.MembersManage)
            .RequireRecentReauth()
            .LimitMutations()
            .WithName("ChangeTenantMemberRole")
            .WithSummary("Muda o papel do membro (só proprietário; exige reautenticação recente). O último proprietário não é rebaixado.")
            .Produces<MemberResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound, ProblemResult.ContentType)
            .Produces<ApiProblem>(StatusCodes.Status422UnprocessableEntity, ProblemResult.ContentType);

        return app;
    }

    private static ProblemResult Validation(string field, string message) =>
        new ProblemResult(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { [field] = [message] }));

    private static async Task<IResult> List(IMemberStore members, ITenantContextAccessor accessor, string? limit, string? after, string? role, string? status, CancellationToken cancellationToken)
    {
        var take = DefaultLimit;
        if (limit is not null && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out take) || take is < 1 or > MaxLimit))
        {
            return Validation("limit", $"Informe um número de 1 a {MaxLimit}.");
        }

        Guid? cursor = null;
        if (after is not null)
        {
            if (!Guid.TryParse(after, out var parsed))
            {
                return Validation("after", "Cursor inválido.");
            }

            cursor = parsed;
        }

        if (role is not null && !TenantRoles.IsValid(role))
        {
            return Validation("role", "Papel inválido.");
        }

        if (status is not null && status is not ("active" or "disabled"))
        {
            return Validation("status", "Estado inválido.");
        }

        var self = accessor.Current!.UserId;
        var page = await members.ListAsync(new MemberQuery(role, status, cursor, take), cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new MemberListResponse([.. page.Items.Select(m => MemberResponse.From(m, self))], page.NextCursor));
    }

    private static async Task<IResult> Get(string userId, IMemberStore members, ITenantContextAccessor accessor, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(userId, out var id))
        {
            return Validation("userId", "Identificador inválido.");
        }

        var result = await members.GetAsync(id, cancellationToken).ConfigureAwait(false);
        var self = accessor.Current!.UserId;
        return result.ToHttpResult(m => TypedResults.Ok(MemberResponse.From(m, self)));
    }

    private static async Task<IResult> Deactivate(HttpContext http, string userId, IMemberStore members, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(userId, out var id))
        {
            return Validation("userId", "Identificador inválido.");
        }

        var result = await members.DeactivateAsync(id, ProblemResult.TraceIdOf(http), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> ChangeRole(HttpContext http, string userId, ChangeRoleRequest? request, IMemberStore members, ITenantContextAccessor accessor, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(userId, out var id))
        {
            return Validation("userId", "Identificador inválido.");
        }

        if (!TenantRoles.IsValid(request?.Role))
        {
            return Validation("role", "Informe owner ou editor.");
        }

        var result = await members.ChangeRoleAsync(id, request!.Role!, ProblemResult.TraceIdOf(http), cancellationToken).ConfigureAwait(false);
        var self = accessor.Current!.UserId;
        return result.ToHttpResult(m => TypedResults.Ok(MemberResponse.From(m, self)));
    }

    /// <summary>Corpo de mudança de papel: o papel é a entrada legítima desta rota (só proprietário chega aqui); nunca há <c>tenantId</c>.</summary>
    public sealed record ChangeRoleRequest(string? Role);

    public sealed record MemberResponse(Guid UserId, string Role, string Status, DateTimeOffset JoinedAt, bool IsSelf)
    {
        public static MemberResponse From(MemberView view, Guid self) => new(view.UserId, view.Role, view.Status, view.JoinedAt, view.UserId == self);
    }

    public sealed record MemberListResponse(IReadOnlyList<MemberResponse> Items, Guid? NextCursor);
}
