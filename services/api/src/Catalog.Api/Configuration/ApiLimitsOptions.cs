using System.ComponentModel.DataAnnotations;

namespace Catalog.Api.Configuration;

/// <summary>Limites da API (ADR-0003 f, I11). Todos configuráveis; valores iniciais, não medidos.</summary>
public sealed class ApiLimitsOptions
{
    public const string SectionName = "ApiLimits";

    /// <summary>Corpo máximo em bytes (64 KiB). Uploads terão rota própria no F2-05.</summary>
    [Range(1, 10 * 1024 * 1024)]
    public long MaxRequestBodyBytes { get; set; } = 64 * 1024;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);

    [Range(1024, 1024 * 1024)]
    public int MaxRequestHeadersTotalSizeBytes { get; set; } = 16 * 1024;
}
