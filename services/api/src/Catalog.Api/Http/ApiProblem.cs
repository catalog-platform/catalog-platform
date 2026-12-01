using System.Text.Json.Serialization;

namespace Catalog.Api.Http;

/// <summary>Corpo de erro RFC 9457 com extensões <c>errorCode</c>, <c>traceId</c> e <c>fieldErrors</c>.</summary>
public sealed record ApiProblem(
    string Type,
    string Title,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)]
    int Status,
    string Detail,
    string ErrorCode,
    string TraceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);
