namespace Catalog.Application.Errors;

/// <summary>Classe do erro; o mapeamento para HTTP fica em <c>ResultHttpMapper</c> (camada Api).</summary>
public enum ErrorKind
{
    Validation,
    Unauthenticated,
    Forbidden,
    NotFound,
    Conflict,
    BusinessRule,
    RateLimited,
    Unavailable,

    /// <summary>Imprevisto (500). Nunca carrega detalhe interno.</summary>
    Unexpected,

    /// <summary>Corpo acima do limite (413). Extra à tabela do ADR; ver PR da S0.</summary>
    PayloadTooLarge,

    /// <summary>Tempo da requisição esgotado (408). Extra à tabela do ADR; ver PR da S0.</summary>
    Timeout,
}
