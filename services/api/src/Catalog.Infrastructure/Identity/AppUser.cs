using Microsoft.AspNetCore.Identity;

namespace Catalog.Infrastructure.Identity;

/// <summary>Usuário do Identity = linha de <c>app_user</c> (ADR-0003 a). Identidade global, sem RLS; só <c>catalog_auth</c> a escreve.</summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public const string StatusActive = "active";

    public const string PlatformRoleOperator = "operator";

    /// <summary><c>operator</c> ou nulo. Nenhuma rota promove usuário a operador (S5b); só a CLI/plataforma.</summary>
    public string? PlatformRole { get; set; }

    public string? AuthProviderSubject { get; set; }

    public string Status { get; set; } = StatusActive;

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsActive => string.Equals(Status, StatusActive, StringComparison.Ordinal);

    public bool IsOperator => string.Equals(PlatformRole, PlatformRoleOperator, StringComparison.Ordinal);
}
