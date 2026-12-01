using Catalog.Api.Observability;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.UnitTests;

public class RedactionTests
{
    private sealed class StringSink : ILogEventSink
    {
        private readonly JsonLogFormatter _formatter = new();
        private readonly StringWriter _writer = new();

        public string Output => _writer.ToString();

        public void Emit(LogEvent logEvent) => _formatter.Format(logEvent, _writer);
    }

    private static (ILogger Logger, StringSink Sink) Create()
    {
        var sink = new StringSink();
        var logger = new LoggerConfiguration()
            .Enrich.With(new RedactingEnricher())
            .Destructure.With(new SensitiveTypesDestructuringPolicy())
            .WriteTo.Sink(sink)
            .CreateLogger();
        return (logger, sink);
    }

    [Fact]
    public void Propriedades_sensiveis_viram_mascara_mesmo_sem_formato_de_email()
    {
        var (logger, sink) = Create();

        logger.Information(
            "Evento {Email} {phone} {Authorization} {Cookie} {SetCookie} {XServiceKey} {Body} {QueryString} {Ok}",
            "SENTINEL_EMAIL", "SENTINEL_PHONE", "SENTINEL_AUTH", "SENTINEL_COOKIE", "SENTINEL_SETCOOKIE", "SENTINEL_KEY",
            "SENTINEL_BODY", "SENTINEL_QUERY", "visivel");

        Assert.DoesNotContain("SENTINEL", sink.Output, StringComparison.Ordinal);
        Assert.Contains("visivel", sink.Output, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mask, sink.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Objetos_destruturados_tem_campos_sensiveis_mascarados()
    {
        var (logger, sink) = Create();

        logger.Information("Pedido {@Pedido}", new { Id = 5, Email = "SENTINEL_OBJ_EMAIL", Contato = new { Telefone = "SENTINEL_TEL" } });

        Assert.DoesNotContain("SENTINEL", sink.Output, StringComparison.Ordinal);
        Assert.Contains("\"Id\":5", sink.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Texto_livre_com_email_telefone_e_bearer_e_limpo()
    {
        var (logger, sink) = Create();

        logger.Information("Falha para maria@exemplo.com tel +55 (11) 91234-5678 Bearer abc.def-123");

        Assert.DoesNotContain("maria@exemplo.com", sink.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("91234", sink.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("abc.def-123", sink.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Excecao_com_email_na_mensagem_e_limpa()
    {
        var (logger, sink) = Create();

        logger.Error(new InvalidOperationException("duplicado: joao@exemplo.com"), "Erro");

        Assert.DoesNotContain("joao@exemplo.com", sink.Output, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", sink.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Saida_tem_os_campos_do_ADR()
    {
        var (logger, sink) = Create();

        logger.Information("oi");

        foreach (var field in new[] { "timeUtc", "level", "traceId", "requestId", "tenantId", "userId", "releaseVersion", "operation", "durationMs" })
        {
            Assert.Contains($"\"{field}\":", sink.Output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Objetos_http_nao_sao_destruturados()
    {
        var (logger, sink) = Create();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Headers.Authorization = "SENTINEL_HEADER";

        logger.Information("Ctx {@Context} {@Headers}", context, context.Request.Headers);

        Assert.DoesNotContain("SENTINEL", sink.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Email", true)]
    [InlineData("set-cookie", true)]
    [InlineData("X_Service_Key", true)]
    [InlineData("Route", false)]
    [InlineData(null, false)]
    public void Nomes_sensiveis(string? name, bool expected) => Assert.Equal(expected, Redactor.IsSensitiveName(name));
}
