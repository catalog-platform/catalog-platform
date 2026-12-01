namespace Catalog.Application.Errors;

/// <summary>Códigos estáveis (ADR-0003 f, somados a docs/07). Não renomear: fazem parte do contrato.</summary>
public static class ErrorCodes
{
    public const string AuthInvalidCredentials = "AUTH_INVALID_CREDENTIALS";
    public const string AuthSessionExpired = "AUTH_SESSION_EXPIRED";
    public const string AuthMfaRequired = "AUTH_MFA_REQUIRED";
    public const string AuthReauthRequired = "AUTH_REAUTH_REQUIRED";
    public const string AuthRateLimited = "AUTH_RATE_LIMITED";
    public const string RateLimited = "RATE_LIMITED";
    public const string CsrfInvalid = "CSRF_INVALID";
    public const string OriginNotAllowed = "ORIGIN_NOT_ALLOWED";
    public const string HostInvalid = "HOST_INVALID";
    public const string SiteNotFound = "SITE_NOT_FOUND";
    public const string TenantAccessDenied = "TENANT_ACCESS_DENIED";
    public const string TenantNotFound = "TENANT_NOT_FOUND";
    public const string LastOwnerRequired = "LAST_OWNER_REQUIRED";
    public const string InvitationInvalid = "INVITATION_INVALID";
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ServiceKeyInvalid = "SERVICE_KEY_INVALID";
    public const string InternalError = "INTERNAL_ERROR";

    // Extras à tabela do ADR (limites da API, seção I11): ver PR da S0.
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string RequestTimeout = "REQUEST_TIMEOUT";

    // Extras da S5a: redefinição de senha e 2º fator.
    public const string PasswordResetInvalid = "PASSWORD_RESET_INVALID";
    public const string MfaCodeInvalid = "MFA_CODE_INVALID";
    public const string MfaStateInvalid = "MFA_STATE_INVALID";

    // Extras da S5c: ciclo de vida do tenant e dominios.
    public const string Conflict = "CONFLICT";
    public const string StateInvalid = "STATE_INVALID";
    public const string LimitReached = "LIMIT_REACHED";
    public const string DomainVerificationFailed = "DOMAIN_VERIFICATION_FAILED";

    // Extra da S2: snapshot de resolucao de tenant ainda nao carregado ou vencido (falha fechada, 503).
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";
}
