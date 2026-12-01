using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>DbContext dos dados de tenant (conexão catalog_app). Só funciona dentro de <see cref="TenantUnitOfWork"/>.</summary>
public sealed class TenantDbContext(DbContextOptions<TenantDbContext> options, TenantScopeState scope) : DbContext(options)
{
    public TenantScopeState Scope { get; } = scope;

    public DbSet<TenantMembershipRow> Memberships => Set<TenantMembershipRow>();

    public DbSet<AuditLogRow> AuditLog => Set<AuditLogRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<TenantMembershipRow>(e =>
        {
            e.ToTable("tenant_membership");
            e.HasKey(x => new { x.TenantId, x.UserId });
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.Role).HasColumnName("role");
            e.Property(x => x.Status).HasColumnName("status");
        });
        modelBuilder.Entity<AuditLogRow>(e =>
        {
            e.ToTable("audit_log");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
            e.Property(x => x.ActorKind).HasColumnName("actor_kind");
            e.Property(x => x.Action).HasColumnName("action");
            e.Property(x => x.EntityType).HasColumnName("entity_type");
            e.Property(x => x.EntityId).HasColumnName("entity_id");
        });
    }
}
