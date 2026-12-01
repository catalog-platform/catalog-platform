using Asp.Versioning;
using Catalog.Api.Configuration;
using Catalog.Api.Endpoints;
using Catalog.Api.Http;
using Catalog.Api.Observability;
using Catalog.Application.Errors;
using Catalog.Infrastructure.Persistence;
using Catalog.Infrastructure.PublicSite;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.Options;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// preserveStaticLogger: cada host (inclusive nos testes) usa o proprio logger, sem sobrescrever Log.Logger.
builder.Host.UseSerilog((context, services, logger) => LoggingSetup.Configure(logger, context.Configuration, services), preserveStaticLogger: true);

builder.WebHost.ConfigureKestrel((context, kestrel) =>
{
    var limits = context.Configuration.GetSection(ApiLimitsOptions.SectionName).Get<ApiLimitsOptions>() ?? new ApiLimitsOptions();
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = limits.MaxRequestBodyBytes;
    kestrel.Limits.MaxRequestHeadersTotalSize = limits.MaxRequestHeadersTotalSizeBytes;
});

builder.Services.AddOptions<ApiLimitsOptions>()
    .BindConfiguration(ApiLimitsOptions.SectionName)
    .ValidateDataAnnotations()
    .Validate(o => o.RequestTimeout > TimeSpan.Zero, "ApiLimits:RequestTimeout deve ser positivo.")
    .ValidateOnStart();

builder.Services.AddOptions<AllowedHostsOptions>()
    .Configure<IConfiguration>((options, configuration) => options.Hosts = AllowedHostsOptions.Parse(configuration["AllowedHosts"]))
    .Validate(
        o => o.Hosts.Count > 0 && !o.Hosts.Contains("*"),
        "AllowedHosts deve listar hosts explícitos (sem '*' e sem lista vazia).")
    .ValidateOnStart();

// A checagem de host é nossa (ProblemDetails HOST_INVALID); o filtro padrão fica aberto para não responder antes.
builder.Services.Configure<Microsoft.AspNetCore.HostFiltering.HostFilteringOptions>(o => o.AllowedHosts = ["*"]);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddCatalogPersistence();
builder.Services.AddTenantResolution();
builder.Services.AddCatalogAuthHttp(builder.Environment);
// A geração do OpenAPI no build sobe o app (ambiente padrão = Production) sem configuração de rede: não é uma partida real.
var isOpenApiBuildTool = string.Equals(System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name, "GetDocument.Insider", StringComparison.Ordinal);
builder.Services.AddOptions<ClientOriginOptions>()
    .BindConfiguration(ClientOriginOptions.SectionName)
    // Em produção o IP vem do proxy confiável (Fly-Client-IP); sem isso todo cliente vira o IP do proxy e o limite de falhas
    // por origem passa a bloquear todo mundo. Decisão: FALHAR a partida (fail-closed) em vez de aviso.
    .Validate(
        o => !builder.Environment.IsProduction() || isOpenApiBuildTool || !string.IsNullOrWhiteSpace(o.ClientIpHeader),
        "Network:ClientIpHeader é obrigatório em produção (ex.: Fly-Client-IP).")
    .ValidateOnStart();
builder.Services.AddSingleton<ClientOrigin>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddRequestTimeouts();
builder.Services.AddOptions<RequestTimeoutOptions>()
    .Configure<IOptions<ApiLimitsOptions>>((options, limits) =>
        options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = limits.Value.RequestTimeout,
            TimeoutStatusCode = StatusCodes.Status408RequestTimeout,
            WriteTimeoutResponse = context => ProblemResult.WriteAsync(context, ErrorCatalog.Get(ErrorCodes.RequestTimeout)),
        });

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    options.ApiVersionReader = new UrlSegmentApiVersionReader();
});

builder.Services.AddOpenApi("v1", options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new()
        {
            Title = "Catalog API",
            Version = "1.0.0",
            Description = "API da plataforma de catálogos multiempresa. Erros seguem RFC 9457 com errorCode, traceId e fieldErrors.",
        };
        return Task.CompletedTask;
    }));

var app = builder.Build();

// TLS termina no proxy: sem isto o antiforgery (cookie Secure) recusa a requisição http recebida da borda.
app.Use((context, next) =>
{
    if (context.RequestServices.GetRequiredService<IOptions<ClientOriginOptions>>().Value.AssumeHttps)
    {
        context.Request.Scheme = Uri.UriSchemeHttps;
    }

    return next(context);
});

// Ordem: log (vê o status final) -> handler global -> host -> limites -> timeout -> endpoints.
app.UseMiddleware<PublicNoStoreMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();
app.UseMiddleware<AllowedHostsMiddleware>();
app.UseMiddleware<RequestLimitsMiddleware>();
app.UseRequestTimeouts();

// Sessão: CORS (allowlist) -> cache privado -> autenticação -> CSRF (Origin + token) -> contexto de tenant -> autorização.
app.UseCors(AuthHttpSetup.CorsPolicy);
app.UseMiddleware<AuthNoStoreMiddleware>();
app.UseAuthentication();
app.UseMiddleware<CsrfMiddleware>();
app.UseMiddleware<TenantContextMiddleware>(); // antes da autorização: a política de permissão lê o contexto montado aqui
app.UseAuthorization();

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();
app.MapV1Endpoints();
app.MapPublicSiteEndpoints();
app.MapSessionEndpoints();
app.MapPasswordAndMfaEndpoints();
app.MapPlatformEndpoints();
app.MapTenantMemberEndpoints();

foreach (var contributor in app.Services.GetServices<IEndpointContributor>())
{
    contributor.Map(app);
}

await app.RunAsync().ConfigureAwait(false);

/// <summary>Ponto de entrada para <c>WebApplicationFactory</c>.</summary>
public partial class Program;
