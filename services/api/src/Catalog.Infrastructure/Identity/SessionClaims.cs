using System.Globalization;
using System.Security.Claims;
using Catalog.Application.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Claims próprios da sessão (ADR-0003 a, N3). <c>auth_start_utc</c> é gravado no login e copiado em TODA reemissão do ticket:
/// o <c>SecurityStampValidator</c> renova o ticket e reinicia <c>IssuedUtc</c>, então só um claim imutável detecta o limite absoluto.
/// </summary>
public static class SessionClaims
{
    public const string AuthStartUtc = "auth_start_utc";
    public const string MfaAtUtc = "mfa_at_utc";
    public const string PlatformRole = "platform_role";

    /// <summary>Instante da última reautenticação por senha (S5a): vale <c>Auth:Reauth:Validity</c> (5 min) para ação sensível; copiado nas reemissões.</summary>
    public const string ReauthAtUtc = "reauth_at_utc";

    /// <summary>Grant ativo do OPERADOR (S5b): gravado só pelo servidor em <c>POST /platform/grants/{id}/activate</c>. É DICA, não autoridade: o middleware relê o grant a cada requisição, sem cache.</summary>
    public const string GrantId = "grant_id";

    /// <summary>Tenant ativo da sessão (ADR b): gravado SÓ pelo servidor (login com uma membership, ou <c>POST /session/tenant</c>). Dica, não autoridade: o middleware revalida a membership a cada requisição.</summary>
    public const string ActiveTenant = "active_tenant";

    // Copiados em TODA reemissão do ticket (o validador do stamp cria um principal novo a partir do usuário).
    private static readonly string[] Immutable = [AuthStartUtc, MfaAtUtc, ActiveTenant, ReauthAtUtc, GrantId];

    public static Claim Timestamp(string type, DateTimeOffset value) =>
        new(type, value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64);

    public static DateTimeOffset? ReadTimestamp(ClaimsPrincipal? principal, string type) =>
        principal?.FindFirst(type) is { } claim
        && long.TryParse(claim.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
        && seconds is > 0 and < 253_402_300_799L
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    /// <summary>Copia os claims imutáveis do principal antigo para o novo (reemissão do ticket pelo validador do stamp).</summary>
    public static void CopyImmutable(ClaimsPrincipal current, ClaimsPrincipal replacement)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(replacement);
        if (replacement.Identity is not ClaimsIdentity identity)
        {
            return;
        }

        foreach (var type in Immutable)
        {
            foreach (var old in identity.FindAll(type).ToArray())
            {
                identity.RemoveClaim(old);
            }

            if (current.FindFirst(type) is { } claim)
            {
                identity.AddClaim(new Claim(claim.Type, claim.Value, claim.ValueType));
            }
        }
    }

    public static Guid? ReadActiveTenant(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirst(ActiveTenant)?.Value, out var id) && id != Guid.Empty ? id : null;

    public static Guid? ReadGrantId(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirst(GrantId)?.Value, out var id) && id != Guid.Empty ? id : null;

    public static bool IsOperator(ClaimsPrincipal? principal) =>
        principal?.HasClaim(PlatformRole, AppUser.PlatformRoleOperator) == true;

    public static TimeSpan AbsoluteLimit(ClaimsPrincipal? principal, AuthOptions.SessionOptions session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return IsOperator(principal) ? session.OperatorAbsolute : session.UserAbsolute;
    }

    /// <summary>
    /// Validação a cada requisição: (1) limite ABSOLUTO pelo claim imutável (ticket sem o claim ou com data absurda é recusado);
    /// (2) só então o validador do SecurityStamp (a cada <c>ValidationInterval</c>). Recusar = ticket descartado e cookie apagado.
    /// </summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = context.HttpContext.RequestServices;
        var session = services.GetRequiredService<IOptions<AuthOptions>>().Value.Session;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        var start = ReadTimestamp(context.Principal, AuthStartUtc);
        // Defesa em profundidade: ticket de operador sem mfa_at_utc nunca vale (não há caminho que o emita, e nenhum deve existir).
        var operatorWithoutMfa = IsOperator(context.Principal) && ReadTimestamp(context.Principal, MfaAtUtc) is null;
        if (operatorWithoutMfa || start is null || start > now.AddMinutes(1) || now - start.Value >= AbsoluteLimit(context.Principal, session))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(context.Scheme.Name).ConfigureAwait(false);
            return;
        }

        await SecurityStampValidator.ValidatePrincipalAsync(context).ConfigureAwait(false);
    }
}

/// <summary>Papel de plataforma no principal (claim fresco a cada reemissão: o factory lê o usuário).</summary>
public sealed class AppClaimsFactory(UserManager<AppUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        if (user.PlatformRole is { Length: > 0 } role)
        {
            identity.AddClaim(new Claim(SessionClaims.PlatformRole, role));
        }

        return identity;
    }
}

/// <summary>Usuário desativado não valida o stamp (defesa extra: desativar também rotaciona o stamp, ADR B3).</summary>
public sealed class AppSignInManager(
    UserManager<AppUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<AppUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<AppUser> confirmation)
    : SignInManager<AppUser>(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
{
    public override async Task<bool> ValidateSecurityStampAsync(AppUser? user, string? securityStamp) =>
        user is { IsActive: true } && await base.ValidateSecurityStampAsync(user, securityStamp).ConfigureAwait(false);
}
