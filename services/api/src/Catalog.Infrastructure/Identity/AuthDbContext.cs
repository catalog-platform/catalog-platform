using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Contexto das tabelas de identidade, conectado como <c>catalog_auth</c> (nenhum GRANT em tabela de tenant; N2e).
/// Mapeia as tabelas criadas pela migration 0001 (snake_case); o EF nunca cria nem altera esquema.
/// </summary>
public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options)
    : IdentityUserContext<AppUser, Guid, IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(b =>
        {
            b.ToTable("app_user");
            b.Property(u => u.Id).HasColumnName("id");
            b.Property(u => u.UserName).HasColumnName("user_name");
            b.Property(u => u.NormalizedUserName).HasColumnName("normalized_user_name");
            b.Property(u => u.Email).HasColumnName("email");
            b.Property(u => u.NormalizedEmail).HasColumnName("email_normalized");
            b.Property(u => u.EmailConfirmed).HasColumnName("email_confirmed");
            b.Property(u => u.PasswordHash).HasColumnName("password_hash");
            b.Property(u => u.SecurityStamp).HasColumnName("security_stamp");
            b.Property(u => u.ConcurrencyStamp).HasColumnName("concurrency_stamp");
            b.Property(u => u.PhoneNumber).HasColumnName("phone_number");
            b.Property(u => u.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
            b.Property(u => u.TwoFactorEnabled).HasColumnName("two_factor_enabled");
            b.Property(u => u.LockoutEnd).HasColumnName("lockout_end");
            b.Property(u => u.LockoutEnabled).HasColumnName("lockout_enabled");
            b.Property(u => u.AccessFailedCount).HasColumnName("access_failed_count");
            b.Property(u => u.PlatformRole).HasColumnName("platform_role");
            b.Property(u => u.AuthProviderSubject).HasColumnName("auth_provider_subject");
            b.Property(u => u.Status).HasColumnName("status");
            b.Property(u => u.CreatedAt).HasColumnName("created_at").ValueGeneratedOnAdd().HasDefaultValueSql("now()");
        });

        builder.Entity<IdentityUserClaim<Guid>>(b =>
        {
            b.ToTable("app_user_claim");
            b.Property(c => c.Id).HasColumnName("id");
            b.Property(c => c.UserId).HasColumnName("user_id");
            b.Property(c => c.ClaimType).HasColumnName("claim_type");
            b.Property(c => c.ClaimValue).HasColumnName("claim_value");
        });

        builder.Entity<IdentityUserLogin<Guid>>(b =>
        {
            b.ToTable("app_user_login");
            b.Property(l => l.LoginProvider).HasColumnName("login_provider");
            b.Property(l => l.ProviderKey).HasColumnName("provider_key");
            b.Property(l => l.ProviderDisplayName).HasColumnName("provider_display_name");
            b.Property(l => l.UserId).HasColumnName("user_id");
        });

        builder.Entity<IdentityUserToken<Guid>>(b =>
        {
            b.ToTable("app_user_token");
            b.Property(t => t.UserId).HasColumnName("user_id");
            b.Property(t => t.LoginProvider).HasColumnName("login_provider");
            b.Property(t => t.Name).HasColumnName("name");
            b.Property(t => t.Value).HasColumnName("value");
        });
    }
}
