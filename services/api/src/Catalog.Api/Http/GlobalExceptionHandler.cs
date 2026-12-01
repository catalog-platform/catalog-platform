using Catalog.Application.Errors;
using Microsoft.AspNetCore.Diagnostics;

namespace Catalog.Api.Http;

/// <summary>
/// Imprevisto vira 500 genérico com <c>traceId</c>. Nunca devolve stack, SQL, caminho nem mensagem da exceção;
/// o detalhe fica só no log do servidor (redigido).
/// </summary>
public sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true; // cliente desistiu; nada a escrever.
        }

        AppError error;
        if (exception is BadHttpRequestException bad)
        {
            error = bad.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? ErrorCatalog.Get(ErrorCodes.PayloadTooLarge)
                : ErrorCatalog.Get(ErrorCodes.ValidationFailed);
        }
        else
        {
            LogUnhandled(logger, exception);
            error = ErrorCatalog.Get(ErrorCodes.InternalError);
        }

        if (httpContext.Response.HasStarted)
        {
            return true;
        }

        await ProblemResult.WriteAsync(httpContext, error).ConfigureAwait(false);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Exceção não tratada")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}
