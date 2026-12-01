namespace Catalog.Application.Auth;

/// <summary>Estado do 2º fator guardado no banco: a chave TOTP só existe PROTEGIDA (Data Protection); o passo evita reuso.</summary>
public sealed record MfaRecord(string? ProtectedKey, long? LastStep, int RecoveryCodesRemaining);

/// <summary>
/// Armazém do 2º fator (papel <c>catalog_auth</c>). Códigos de recuperação existem SÓ como hash (HMAC com chave do servidor), uso único.
/// Todas as escritas condicionais são atômicas no banco: dois pedidos simultâneos com o mesmo código nunca passam os dois.
/// </summary>
public interface IMfaStore
{
    Task<MfaRecord?> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Grava a chave pendente (cadastro ainda não confirmado) e zera o passo. Só se o 2º fator ainda não está ativo.</summary>
    Task<bool> SetPendingKeyAsync(Guid userId, string protectedKey, CancellationToken cancellationToken);

    /// <summary>Anti-reuso: avança o passo SÓ se <paramref name="timeStep"/> for maior que o último aceito (UPDATE condicional).</summary>
    Task<bool> TryAdvanceStepAsync(Guid userId, long timeStep, CancellationToken cancellationToken);

    /// <summary>Confirma o cadastro: grava o passo aceito e substitui os códigos de recuperação, numa transação.</summary>
    Task EnableAsync(Guid userId, long timeStep, IReadOnlyList<byte[]> recoveryHashes, CancellationToken cancellationToken);

    /// <summary>Troca ATÔMICA (CLI): grava a chave protegida, o passo aceito, o conjunto novo de códigos, o flag de 2º fator e o novo SecurityStamp numa transação, sem estado pendente.</summary>
    Task ActivateAsync(Guid userId, string protectedKey, long timeStep, IReadOnlyList<byte[]> recoveryHashes, string newSecurityStamp, CancellationToken cancellationToken);

    Task ReplaceRecoveryCodesAsync(Guid userId, IReadOnlyList<byte[]> recoveryHashes, CancellationToken cancellationToken);

    /// <summary>Marca o código como usado (uma só vez). <c>false</c> se não existe ou já foi usado.</summary>
    Task<bool> TryConsumeRecoveryAsync(Guid userId, byte[] recoveryHash, CancellationToken cancellationToken);

    /// <summary>Apaga a chave, o passo e os códigos (desativação).</summary>
    Task ClearAsync(Guid userId, CancellationToken cancellationToken);
}
