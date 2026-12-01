using Catalog.Application.Errors;

namespace Catalog.Api.Http;

/// <summary>Mapeamento central ErrorKind -> HTTP (ADR-0003 f).</summary>
public static class ResultHttpMapper
{
    public static int StatusCodeFor(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthenticated => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.BusinessRule => StatusCodes.Status422UnprocessableEntity,
        ErrorKind.RateLimited => StatusCodes.Status429TooManyRequests,
        ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        ErrorKind.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
        ErrorKind.Timeout => StatusCodes.Status408RequestTimeout,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static string TitleFor(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => "Dados inválidos",
        ErrorKind.Unauthenticated => "Não autenticado",
        ErrorKind.Forbidden => "Acesso negado",
        ErrorKind.NotFound => "Não encontrado",
        ErrorKind.Conflict => "Conflito",
        ErrorKind.BusinessRule => "Regra de negócio",
        ErrorKind.RateLimited => "Muitas solicitações",
        ErrorKind.Unavailable => "Serviço indisponível",
        ErrorKind.PayloadTooLarge => "Conteúdo grande demais",
        ErrorKind.Timeout => "Tempo esgotado",
        _ => "Erro interno",
    };

    public static ApiProblem ToProblem(AppError error, string traceId)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ApiProblem(
            Type: "https://docs.plataforma.exemplo/errors/" + error.Code.ToLowerInvariant().Replace('_', '-'),
            Title: TitleFor(error.Kind),
            Status: StatusCodeFor(error.Kind),
            Detail: error.Message,
            ErrorCode: error.Code,
            TraceId: traceId,
            FieldErrors: error.FieldErrors);
    }

    public static IResult ToHttpResult(this Result result, Func<IResult>? onSuccess = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess
            ? onSuccess?.Invoke() ?? TypedResults.NoContent()
            : new ProblemResult(result.Error!);
    }

    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess(result.Value) : new ProblemResult(result.Error!);
    }
}
