using System.Diagnostics;
using Catalog.Application.Errors;

namespace Catalog.Api.Http;

/// <summary>Escreve um <see cref="AppError"/> como <c>application/problem+json</c>.</summary>
public sealed class ProblemResult(AppError error) : IResult
{
    public const string ContentType = "application/problem+json";

    public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, error);

    /// <summary>Mesmo valor usado nos logs (<c>traceId</c>), para correlação.</summary>
    public static string TraceIdOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Activity.Current?.Id ?? context.TraceIdentifier;
    }

    public static Task WriteAsync(HttpContext context, AppError error)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(error);
        var problem = ResultHttpMapper.ToProblem(error, TraceIdOf(context));
        context.Response.StatusCode = problem.Status;
        if (error.Kind == ErrorKind.Unavailable && !context.Response.Headers.ContainsKey("Retry-After"))
        {
            context.Response.Headers.RetryAfter = "5"; // 503 (snapshot de hosts vencido, semáforo do PBKDF2 cheio): tente de novo em instantes
        }

        return context.Response.WriteAsJsonAsync(problem, options: null, contentType: ContentType, CancellationToken.None); // RequestAborted já está cancelado no timeout
    }
}
