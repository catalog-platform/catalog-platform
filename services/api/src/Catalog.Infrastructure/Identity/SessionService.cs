using System.Security.Claims;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Application.Tenants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>Casos de uso de sessão: login, logout e "sair de todos". Só este tipo toca no cookie de sessão.</summary>
public sealed class SessionService(
    LoginService login,
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    IAuthEventWriter events,
    IUserTenantDirectory tenants,
    TimeProvider time,
    IOptions<AuthOptions> options)
{
    public const string SessionCookieName = "__Host-cat.sid";
    public const string TwoFactorCookieName = "__Host-cat.2fa";

    /// <summary>
    /// Autentica e emite o ticket. Erro <c>AUTH_INVALID_CREDENTIALS</c> é idêntico para toda causa de recusa. Com 2º fator ativo
    /// grava só o cookie intermediário <c>__Host-cat.2fa</c> (5 min) e devolve <c>AUTH_MFA_REQUIRED</c>; a verificação do código é da S5a.
    /// </summary>
    public async Task<Result<Guid>> LoginAsync(HttpContext http, string? email, string? password, string? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        var verified = await login.VerifyAsync(email, password, ip, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        if (!verified.IsSuccess)
        {
            return Result<Guid>.Fail(verified.Error!);
        }

        var user = verified.Value.User;
        var now = time.GetUtcNow();
        var session = options.Value.Session;

        if (user.TwoFactorEnabled || user.IsOperator)
        {
            // Operador NUNCA recebe sessão só com a senha (ADR a, MFA obrigatório): sem 2º fator ativo nem o cookie intermediário sai
            // (o cadastro do MFA é da S5a); com 2º fator, só o cookie intermediário até a verificação do código (S5a).
            if (user.TwoFactorEnabled)
            {
                var identity = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
                identity.AddClaim(new Claim(ClaimTypes.Name, user.Id.ToString()));
                await http.SignInAsync(
                    IdentityConstants.TwoFactorUserIdScheme,
                    new ClaimsPrincipal(identity),
                    new AuthenticationProperties { IsPersistent = false, IssuedUtc = now, ExpiresUtc = now + session.TwoFactorCookie }).ConfigureAwait(false);
            }

            await events.WriteAsync(AuthEventKinds.TwoFactorRequired, user.Id, verified.Value.IdentifierHash, ip, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
            return Result<Guid>.Fail(ErrorCatalog.Get(ErrorCodes.AuthMfaRequired));
        }

        // Tenant ativo automático só com UMA membership ativa (ADR b); com várias, o cliente escolhe por POST /session/tenant.
        var memberships = await tenants.ListActiveAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await SignInAsync(http, user, mfaAtUtc: null, activeTenant: memberships.Count == 1 ? memberships[0].TenantId : null).ConfigureAwait(false);
        await events.WriteAsync(AuthEventKinds.LoginSucceeded, user.Id, verified.Value.IdentifierHash, ip, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return Result<Guid>.Ok(user.Id);
    }

    /// <summary>
    /// Emite o ticket de sessão. <paramref name="mfaAtUtc"/> é o instante da verificação do 2º fator (S5a): OBRIGATÓRIO para operador,
    /// cujo ticket leva <c>mfa_at_utc</c>. Sem ele, operador não tem sessão (lança): nenhum caminho dá privilégio de plataforma só com a senha.
    /// </summary>
    public async Task SignInAsync(HttpContext http, AppUser user, DateTimeOffset? mfaAtUtc, Guid? activeTenant = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(user);
        if (user.IsOperator && mfaAtUtc is null)
        {
            throw new InvalidOperationException("Sessão de operador exige 2º fator verificado (mfa_at_utc).");
        }

        var now = time.GetUtcNow();
        var session = options.Value.Session;
        var principal = await signIn.CreateUserPrincipalAsync(user).ConfigureAwait(false);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(SessionClaims.Timestamp(SessionClaims.AuthStartUtc, now));
        if (mfaAtUtc is { } mfa)
        {
            identity.AddClaim(SessionClaims.Timestamp(SessionClaims.MfaAtUtc, mfa));
        }

        if (activeTenant is { } tenant)
        {
            identity.AddClaim(new Claim(SessionClaims.ActiveTenant, tenant.ToString()));
        }

        var idle = user.IsOperator ? session.OperatorIdle : session.UserIdle;
        await http.SignInAsync(
            IdentityConstants.ApplicationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true, IssuedUtc = now, ExpiresUtc = now + idle }).ConfigureAwait(false);
        http.User = principal; // o token antiforgery regenerado a seguir precisa nascer já atrelado à nova identidade
    }

    /// <summary>
    /// Troca o tenant ativo: reemite o ticket com o claim novo e os claims imutáveis (<c>auth_start_utc</c>, <c>mfa_at_utc</c>) preservados,
    /// então a expiração absoluta NÃO reinicia. Chamar só depois de validar a membership (<see cref="IUserTenantDirectory"/>).
    /// </summary>
    public async Task<Result> SelectTenantAsync(HttpContext http, Guid tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        var authenticated = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        var user = await users.GetUserAsync(http.User).ConfigureAwait(false);
        if (!authenticated.Succeeded || user is null)
        {
            return Result.Fail(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));
        }

        var now = time.GetUtcNow();
        var principal = await signIn.CreateUserPrincipalAsync(user).ConfigureAwait(false);
        SessionClaims.CopyImmutable(authenticated.Principal!, principal);
        var identity = (ClaimsIdentity)principal.Identity!;
        foreach (var old in identity.FindAll(SessionClaims.ActiveTenant).ToArray())
        {
            identity.RemoveClaim(old);
        }

        identity.AddClaim(new Claim(SessionClaims.ActiveTenant, tenantId.ToString()));
        var idle = user.IsOperator ? options.Value.Session.OperatorIdle : options.Value.Session.UserIdle;
        await http.SignInAsync(
            IdentityConstants.ApplicationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true, IssuedUtc = now, ExpiresUtc = now + idle }).ConfigureAwait(false);
        http.User = principal;
        return Result.Ok();
    }

    /// <summary>
    /// Apaga o cookie. NÃO invalida um ticket já copiado: o stamp é por usuário (ADR B3 [A]); só "sair de todos", troca de senha
    /// ou desativação o rotacionam.
    /// </summary>
    public async Task LogoutAsync(HttpContext http, string? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        var userId = ReadUserId(http.User);
        await ClearCookiesAsync(http).ConfigureAwait(false);
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
        await events.WriteAsync(AuthEventKinds.Logout, userId, null, ip, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Rotaciona o SecurityStamp do usuário: todo ticket emitido antes é recusado em até <c>ValidationInterval</c> (1 min).</summary>
    public async Task<Result> LogoutAllAsync(HttpContext http, string? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        var user = await users.GetUserAsync(http.User).ConfigureAwait(false);
        if (user is null)
        {
            return Result.Fail(ErrorCatalog.Get(ErrorCodes.AuthSessionExpired));
        }

        var update = await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        if (!update.Succeeded)
        {
            throw new InvalidOperationException("Falha ao rotacionar o SecurityStamp.");
        }

        await ClearCookiesAsync(http).ConfigureAwait(false);
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
        await events.WriteAsync(AuthEventKinds.LogoutAll, user.Id, null, ip, http.TraceIdentifier, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    private static async Task ClearCookiesAsync(HttpContext http)
    {
        await http.SignOutAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        if (http.Request.Cookies.ContainsKey(TwoFactorCookieName))
        {
            await http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        }
    }

    private static Guid? ReadUserId(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
