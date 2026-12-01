namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Allowlist de tabelas isentas de RLS (ADR-0003 d). Só cresce por PR com justificativa. Toda outra tabela com
/// coluna <c>tenant_id</c> deve ter ENABLE + FORCE RLS e ao menos uma política (teste de arquitetura).
/// </summary>
public static class RlsExemptTables
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "tenant",
        "tenant_domain",
        "app_user",
        "app_user_claim",
        "app_user_login",
        "app_user_token",
        "auth_lockout",
        "auth_event",
        "mfa_recovery_code",
        "service_client",
        "platform_audit_log",
        "data_protection_key",
        "__EFMigrationsHistory",
    };
}
