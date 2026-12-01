using System.Text.Json.Nodes;
using Catalog.Api.Http;
using Catalog.Api.Observability;
using Catalog.Application.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.UnitTests;

public class HttpMappingTests
{
    private static async Task<(int Status, string? ContentType, JsonNode Body)> Run(IResult result)
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        var text = await new StreamReader(context.Response.Body).ReadToEndAsync();
        return (context.Response.StatusCode, context.Response.ContentType, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!);
    }

    [Fact]
    public async Task ProblemResult_escreve_status_content_type_e_corpo()
    {
        var (status, contentType, body) = await Run(new ProblemResult(ErrorCatalog.Get(ErrorCodes.TenantAccessDenied)));

        Assert.Equal(403, status);
        Assert.StartsWith("application/problem+json", contentType, StringComparison.Ordinal);
        Assert.Equal("TENANT_ACCESS_DENIED", (string?)body["errorCode"]);
        Assert.Equal("Você não tem permissão para esta operação.", (string?)body["detail"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)body["traceId"]));
    }

    [Fact]
    public async Task ToHttpResult_de_Result_sem_valor()
    {
        var ok = await Run(Result.Ok().ToHttpResult());
        Assert.Equal(204, ok.Status);

        var custom = await Run(Result.Ok().ToHttpResult(() => Results.Accepted()));
        Assert.Equal(202, custom.Status);

        var fail = await Run(Result.Fail(ErrorCatalog.Get(ErrorCodes.LastOwnerRequired)).ToHttpResult());
        Assert.Equal(422, fail.Status);
        Assert.Equal("LAST_OWNER_REQUIRED", (string?)fail.Body["errorCode"]);
    }

    [Fact]
    public async Task ToHttpResult_de_Result_de_T()
    {
        var ok = await Run(Result<int>.Ok(5).ToHttpResult(v => Results.Ok(new { valor = v })));
        Assert.Equal(200, ok.Status);
        Assert.Equal(5, (int?)ok.Body["valor"]);

        var fail = await Run(Result<int>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound)).ToHttpResult(v => Results.Ok(v)));
        Assert.Equal(404, fail.Status);
        Assert.Equal("TENANT_NOT_FOUND", (string?)fail.Body["errorCode"]);
    }

    [Fact]
    public void ToHttpResult_valida_argumentos()
    {
        Assert.Throws<ArgumentNullException>(() => ((Result)null!).ToHttpResult());
        Assert.Throws<ArgumentNullException>(() => Result<int>.Ok(1).ToHttpResult(null!));
    }

    private sealed class Sink : ILogEventSink
    {
        private readonly StringWriter _writer = new();

        public string Output => _writer.ToString();

        public void Emit(LogEvent logEvent) => new JsonLogFormatter().Format(logEvent, _writer);
    }

    [Theory]
    [InlineData("00-1234567890abcdef1234567890abcdef-1234567890abcdef-01")]
    [InlineData("0HNQ1234567890ABCDEF")]
    public void Ids_tecnicos_com_corridas_de_10_digitos_nao_sao_alterados_pela_redacao(string id)
    {
        var sink = new Sink();
        var logger = new LoggerConfiguration().Enrich.With(new RedactingEnricher()).WriteTo.Sink(sink).CreateLogger();

        logger.ForContext("traceId", id).ForContext("requestId", id).Information("msg");

        var json = JsonNode.Parse(sink.Output)!;
        Assert.Equal(id, (string?)json["traceId"]);
        Assert.Equal(id, (string?)json["requestId"]);
    }

    [Theory]
    [InlineData("tel 11912345678 ok")]
    [InlineData("tel +55 (11) 91234-5678 ok")]
    public void Telefones_continuam_sendo_mascarados(string text)
    {
        var scrubbed = Redactor.Scrub(text);
        Assert.DoesNotContain("1234", scrubbed, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mask, scrubbed, StringComparison.Ordinal);
    }
}
