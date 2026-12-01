namespace Catalog.Application.Errors;

/// <summary>Erro esperado de aplicação. <paramref name="Message"/> é público, em português.</summary>
public sealed record AppError(
    string Code,
    string Message,
    ErrorKind Kind,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);
