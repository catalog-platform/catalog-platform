namespace Catalog.Infrastructure.Persistence;

// Entidades EF internas da Infrastructure: nunca saem pela API (AGENTS.md). Mapeadas só no que as fatias usam.
public sealed class TenantMembershipRow
{
    public Guid TenantId { get; set; }

    public Guid UserId { get; set; }

    public string Role { get; set; } = "";

    public string Status { get; set; } = "active";
}

public sealed class AuditLogRow
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid? ActorUserId { get; set; }

    public string ActorKind { get; set; } = "user";

    public string Action { get; set; } = "";

    public string EntityType { get; set; } = "";

    public string? EntityId { get; set; }
}
