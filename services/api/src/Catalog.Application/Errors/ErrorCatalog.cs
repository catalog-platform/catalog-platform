using System.Collections.Frozen;

namespace Catalog.Application.Errors;

/// <summary>Mensagem pública e classe de cada código. Fonte única para API e testes.</summary>
public static class ErrorCatalog
{
    private static readonly FrozenDictionary<string, AppError> Entries = new[]
    {
        New(ErrorCodes.AuthInvalidCredentials, "E-mail ou senha incorretos.", ErrorKind.Unauthenticated),
        New(ErrorCodes.AuthSessionExpired, "Sua sessão expirou. Entre novamente.", ErrorKind.Unauthenticated),
        New(ErrorCodes.AuthMfaRequired, "Confirme o segundo fator para continuar.", ErrorKind.Unauthenticated),
        New(ErrorCodes.AuthReauthRequired, "Confirme sua senha para continuar.", ErrorKind.Unauthenticated),
        New(ErrorCodes.AuthRateLimited, "Muitas tentativas. Tente novamente em instantes.", ErrorKind.RateLimited),
        New(ErrorCodes.RateLimited, "Muitas solicitações. Tente novamente em instantes.", ErrorKind.RateLimited),
        New(ErrorCodes.CsrfInvalid, "Não foi possível confirmar a origem da solicitação.", ErrorKind.Forbidden),
        New(ErrorCodes.OriginNotAllowed, "Origem não permitida.", ErrorKind.Forbidden),
        New(ErrorCodes.HostInvalid, "Endereço do site inválido.", ErrorKind.Validation),
        New(ErrorCodes.SiteNotFound, "Site não encontrado.", ErrorKind.NotFound),
        New(ErrorCodes.TenantAccessDenied, "Você não tem permissão para esta operação.", ErrorKind.Forbidden),
        New(ErrorCodes.TenantNotFound, "Não encontrado.", ErrorKind.NotFound),
        New(ErrorCodes.LastOwnerRequired, "A loja precisa de ao menos um proprietário.", ErrorKind.BusinessRule),
        New(ErrorCodes.InvitationInvalid, "Convite inválido ou expirado.", ErrorKind.BusinessRule),
        New(ErrorCodes.ValidationFailed, "Confira os campos informados.", ErrorKind.Validation),
        New(ErrorCodes.PasswordResetInvalid, "Link de redefinição inválido ou expirado. Peça um novo.", ErrorKind.BusinessRule),
        New(ErrorCodes.MfaCodeInvalid, "Código inválido ou expirado.", ErrorKind.Unauthenticated),
        New(ErrorCodes.MfaStateInvalid, "Operação indisponível para o estado atual do segundo fator.", ErrorKind.BusinessRule),
        New(ErrorCodes.ServiceKeyInvalid, "Credencial de serviço inválida.", ErrorKind.Unauthenticated),
        New(ErrorCodes.InternalError, "Não foi possível concluir. Tente novamente.", ErrorKind.Unexpected),
        New(ErrorCodes.PayloadTooLarge, "O conteúdo enviado é grande demais.", ErrorKind.PayloadTooLarge),
        New(ErrorCodes.RequestTimeout, "A solicitação demorou demais. Tente novamente.", ErrorKind.Timeout),
        New(ErrorCodes.Conflict, "Já existe um registro com esses dados.", ErrorKind.Conflict),
        New(ErrorCodes.StateInvalid, "Esta operação não é possível no estado atual.", ErrorKind.Conflict),
        New(ErrorCodes.LimitReached, "Limite atingido. Conclua ou remova itens pendentes e tente novamente.", ErrorKind.BusinessRule),
        New(ErrorCodes.DomainVerificationFailed, "Não foi possível confirmar o domínio. Confira o código e o prazo.", ErrorKind.BusinessRule),
        New(ErrorCodes.ServiceUnavailable, "Serviço temporariamente indisponível. Tente novamente.", ErrorKind.Unavailable),
    }.ToFrozenDictionary(e => e.Code, StringComparer.Ordinal);

    public static IReadOnlyCollection<AppError> All => Entries.Values;

    public static AppError Get(string code) =>
        Entries.TryGetValue(code, out var error)
            ? error
            : throw new ArgumentException($"Código de erro desconhecido: {code}", nameof(code));

    public static AppError Get(string code, IReadOnlyDictionary<string, string[]>? fieldErrors) =>
        Get(code) with { FieldErrors = fieldErrors };

    private static AppError New(string code, string message, ErrorKind kind) => new(code, message, kind);
}
