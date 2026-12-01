using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>Cookies de sessão e 2º fator, antiforgery, CORS e autorização (ADR-0003 a e g).</summary>
public static class AuthHttpSetup
{
    public const string CorsPolicy = "catalog-admin";
    public const string CsrfCookieName = "__Host-cat.csrf";

    public static IServiceCollection AddCatalogAuthHttp(this IServiceCollection services, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddCatalogIdentityCore().AddCatalogSessionSecurity();

        services.AddOptions<AllowedOriginsOptions>()
            .BindConfiguration(AllowedOriginsOptions.SectionName)
            .Validate(o => o.Check(environment.IsProduction()) is null, "Cors:AllowedOrigins inválido (sem '*', origens exatas; https em produção).")
            .ValidateOnStart();
        services.AddSingleton<AllowedOrigins>();

        // Camada 3 do CSRF: cookie próprio (__Host-, Strict) + cabeçalho X-XSRF-TOKEN, inclusive no login.
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfMiddleware.HeaderName;
            options.Cookie.Name = CsrfCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.Cookie.Domain = null;
        });

        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.TwoFactorUserIdScheme)
            // Nunca emitido (sem "lembrar deste dispositivo", ADR a); registrado só porque SignInManager.SignOutAsync o apaga.
            .AddCookie(IdentityConstants.TwoFactorRememberMeScheme);
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<AuthOptions>, TimeProvider>((options, auth, time) =>
            {
                ConfigureCookie(options, SessionService.SessionCookieName, time);
                options.ExpireTimeSpan = auth.Value.Session.UserIdle; // por usuário, o ticket leva o próprio ExpiresUtc (operador: 15 min)
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = SessionClaims.ValidateAsync,
                    OnRedirectToLogin = context => ProblemResult.WriteAsync(context.HttpContext, ErrorCatalog.Get(ErrorCodes.AuthSessionExpired)),
                    OnRedirectToAccessDenied = context => ProblemResult.WriteAsync(context.HttpContext, ErrorCatalog.Get(ErrorCodes.TenantAccessDenied)),
                };
            });
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme)
            .Configure<IOptions<AuthOptions>, TimeProvider>((options, auth, time) =>
            {
                ConfigureCookie(options, SessionService.TwoFactorCookieName, time);
                options.ExpireTimeSpan = auth.Value.Session.TwoFactorCookie;
                options.Cookie.MaxAge = auth.Value.Session.TwoFactorCookie;
                options.SlidingExpiration = false;
            });
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme)
            .Configure<TimeProvider>((options, time) => ConfigureCookie(options, "__Host-cat.2fa-rm", time));
        // Autorização por PERMISSÃO (ADR b): uma política por permissão; nenhum endpoint de tenant nomeia papel.
        services.AddAuthorization(authorization =>
        {
            foreach (var permission in Permissions.All)
            {
                authorization.AddPolicy(permission, policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
            }
        });
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        // Plataforma: SÓ quem tem platform_role=operator no ticket (papel de membership, por si, nunca basta).
        services.AddAuthorization(authorization => authorization.AddPolicy(
            Catalog.Api.Endpoints.PlatformEndpoints.OperatorPolicy,
            policy => policy.RequireAuthenticatedUser().RequireClaim(SessionClaims.PlatformRole, AppUser.PlatformRoleOperator)));

        // CORS: negado por padrão; só a allowlist exata, com credenciais; nunca '*' nem Origin refletido sem checagem.
        services.AddOptions<CorsOptions>().Configure<AllowedOrigins>((cors, allowed) =>
            cors.AddPolicy(CorsPolicy, policy => policy
                .SetIsOriginAllowed(allowed.Contains)
                .AllowCredentials()
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                .WithHeaders("Content-Type", CsrfMiddleware.HeaderName)
                .WithExposedHeaders("Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));
        services.AddCors();
        return services.DisableEagerKeyRingLoad();
    }

    private static void ConfigureCookie(CookieAuthenticationOptions options, string name, TimeProvider time)
    {
        options.TimeProvider = time;
        options.Cookie.Name = name;                              // prefixo __Host-: Secure, Path=/ e sem Domain
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;
        options.Cookie.IsEssential = true;
    }
}
