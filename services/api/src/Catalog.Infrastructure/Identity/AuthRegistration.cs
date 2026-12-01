using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Infrastructure.Email;
using Catalog.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.Infrastructure.Identity;

public static class AuthRegistration
{
    /// <summary>
    /// Identity core (sem UI) sobre <c>catalog_auth</c>: hasher PBKDF2 220.000 em NFKC, política de senha, lockout NATIVO DESLIGADO
    /// (a fonte única é <c>auth_lockout</c>), e-mail confirmado obrigatório. Usado pela API e pela CLI.
    /// </summary>
    public static IServiceCollection AddCatalogIdentityCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // O token de redefinição e o 2º fator usam o Data Protection (anel por ambiente em data_protection_key); o anel só é lido no 1º uso.
        services.AddCatalogDataProtection();
        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate<IConfiguration>(
                (o, configuration) => !DatabaseRegistration.IsConfigured(configuration) || o.Check() is null,
                "Auth: configuração inválida (Auth:IdentifierHmacKey base64 >= 32 bytes, prazos positivos).")
            .Validate(
                _ => Catalog.Domain.Authentication.PasswordPolicy.NormalizationAvailable(),
                "Normalização NFKC indisponível (ICU ausente ou InvariantGlobalization ligado): a política de senha exige NFKC.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddKeyedSingleton<NpgsqlDataSource>(DatabaseConnectionNames.Auth, (sp, _) =>
            new NpgsqlDataSourceBuilder(sp.GetRequiredService<IConfiguration>().GetConnectionString(DatabaseConnectionNames.Auth)
                ?? throw new InvalidOperationException($"ConnectionStrings:{DatabaseConnectionNames.Auth} não configurada.")).Build());
        services.AddDbContext<AuthDbContext>((sp, options) =>
            options.UseNpgsql(sp.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.Auth)));

        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = true;

                // Composição por regra do Identity desligada: a política (NFKC, 12 a 256, comuns, identidade) é PasswordPolicy.
                options.Password.RequiredLength = 1;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;

                // Lockout nativo DESLIGADO: auth_lockout é a única contagem (ADR a, N4).
                options.Lockout.AllowedForNewUsers = false;
                options.Lockout.MaxFailedAccessAttempts = int.MaxValue;
            })
            .AddEntityFrameworkStores<AuthDbContext>()
            .AddSignInManager<AppSignInManager>()
            .AddPasswordValidator<PasswordPolicyValidator>()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.Name);

        // Token de redefinição: provedor próprio (relógio = TimeProvider, validade = Auth:Reset:TokenLifespan, 30 min).
        services.Configure<IdentityOptions>(identity => identity.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.Name);

        services.Replace(ServiceDescriptor.Scoped<IPasswordHasher<AppUser>, NormalizingPasswordHasher>());
        services.Replace(ServiceDescriptor.Singleton<ILookupNormalizer, EmailLookupNormalizer>());
        services.Replace(ServiceDescriptor.Scoped<IUserClaimsPrincipalFactory<AppUser>, AppClaimsFactory>());

        services.TryAddSingleton(sp => IdentifierHasher.FromBase64(sp.GetRequiredService<IOptions<AuthOptions>>().Value.IdentifierHmacKey));
        services.TryAddSingleton<DummyCredential>(sp => new DummyCredential(new NormalizingPasswordHasher(sp.GetRequiredService<IOptions<AuthOptions>>())));
        services.TryAddSingleton(sp => new AuthAbuseLimiter(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IOptions<AuthOptions>>().Value));
        services.TryAddSingleton(sp => new PasswordHashGate(sp.GetRequiredService<IOptions<AuthOptions>>().Value.Hashing));
        services.TryAddScoped<ILockoutStore, NpgsqlLockoutStore>();
        services.TryAddScoped<IMfaStore, NpgsqlMfaStore>();
        services.TryAddSingleton<EmailChannel>();
        services.TryAddSingleton<IEmailEnqueuer>(sp => sp.GetRequiredService<EmailChannel>());
        services.TryAddSingleton<EmailOutbox>();
        services.TryAddScoped<IEmailSender, FakeEmailSender>();
        services.TryAddScoped<SecurityNotifier>();
        services.TryAddScoped<MfaService>();
        services.TryAddScoped<PasswordResetService>();
        services.TryAddScoped<Catalog.Infrastructure.Platform.PlatformGrantService>();
        services.TryAddScoped<IAuthEventWriter, NpgsqlAuthEventWriter>();
        services.TryAddScoped<LoginService>();
        services.TryAddScoped<SessionService>();
        services.TryAddScoped<UserProvisioningService>();
        return services;
    }

    /// <summary>Validador de stamp (1 min), Data Protection com anel e chave-mestra por ambiente e limitador de login.</summary>
    public static IServiceCollection AddCatalogSessionSecurity(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<ISecurityStampValidator, SecurityStampValidator<AppUser>>();
        services.AddOptions<SecurityStampValidatorOptions>()
            .Configure<IOptions<AuthOptions>, TimeProvider>((options, auth, time) =>
            {
                options.ValidationInterval = auth.Value.Session.ValidationInterval;
                options.TimeProvider = time;
                // O validador reemite o ticket e reinicia IssuedUtc: os claims imutáveis precisam ir junto (limite absoluto, MFA recente).
                options.OnRefreshingPrincipal = context =>
                {
                    SessionClaims.CopyImmutable(context.CurrentPrincipal!, context.NewPrincipal!);
                    return Task.CompletedTask;
                };
            });

        services.AddCatalogDataProtection();

        services.TryAddSingleton(sp => new LoginRateLimiter(
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IOptions<AuthOptions>>().Value.Login.PerOriginPerMinute));
        services.AddHostedService<EmailDispatchService>();
        return services;
    }

    /// <summary>Data Protection com anel e chave-mestra por ambiente (usado pela API e pela CLI de cadastro de 2º fator).</summary>
    public static IServiceCollection AddCatalogDataProtection(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ServiceType == typeof(MasterKeyCipher)))
        {
            return services; // idempotente: o token de redefinição (Identity core) e a sessão compartilham o mesmo anel
        }

        services.AddOptions<DataProtectionSettings>()
            .BindConfiguration(DataProtectionSettings.SectionName)
            .Validate<IConfiguration>(
                (o, configuration) => !DatabaseRegistration.IsConfigured(configuration) || o.Check() is null,
                "DataProtection: Ring e MasterKey (base64 >= 32 bytes) são obrigatórios por ambiente.")
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<DataProtectionSettings>>().Value);
        services.AddSingleton(sp => new MasterKeyCipher(sp.GetRequiredService<DataProtectionSettings>()));
        services.AddDataProtection()
            .SetApplicationName("catalog-api")
            .SetDefaultKeyLifetime(TimeSpan.FromDays(90));
        DisableEagerKeyRingLoad(services);
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp => new KeyManagementSetup(sp));
        return services;
    }

    /// <summary>
    /// O anel é inicializado no primeiro uso, não na partida: hosts sem banco (geração do OpenAPI, testes) sobem sem tocar nele.
    /// Chame de novo depois de qualquer outro <c>AddDataProtection</c> (ex.: antiforgery), que re-registra o serviço de partida.
    /// </summary>
    public static IServiceCollection DisableEagerKeyRingLoad(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var descriptor in services.Where(d => d.ImplementationType?.Name == "DataProtectionHostedService").ToArray())
        {
            services.Remove(descriptor);
        }

        return services;
    }
}
