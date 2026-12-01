using System.Reflection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.Api.Observability;

public static class LoggingSetup
{
    public static void Configure(LoggerConfiguration logger, IConfiguration configuration, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);

        logger
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("releaseVersion", ReleaseVersion(configuration))
            .Enrich.With(new RequestContextEnricher(services.GetRequiredService<IHttpContextAccessor>()))
            .Enrich.With(new RedactingEnricher()) // sempre por último
            .Destructure.With(new SensitiveTypesDestructuringPolicy())
            .WriteTo.Console(new JsonLogFormatter());

        // Sinks adicionais registrados no DI (usado pelos testes para capturar a saída real).
        foreach (var sink in services.GetServices<ILogEventSink>())
        {
            logger.WriteTo.Sink(sink);
        }
    }

    private static string ReleaseVersion(IConfiguration configuration)
    {
        var configured = configuration["Release:Version"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return typeof(LoggingSetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0";
    }
}
