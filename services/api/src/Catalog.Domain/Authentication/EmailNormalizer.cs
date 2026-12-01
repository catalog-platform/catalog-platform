using System.Text;

namespace Catalog.Domain.Authentication;

/// <summary>
/// Normalização única de e-mail (identidade, <c>identifier_hash</c>, convites S6): corta espaços, NFKC e minúsculas
/// invariantes. Função pura. <c>app_user.email_normalized</c> e <c>tenant_invitation.email_normalized</c> usam a mesma regra.
/// </summary>
public static class EmailNormalizer
{
    public const int MaxLength = 254;

    public static string Normalize(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        // Texto com não-caractere (U+FFFE/U+FFFF) ou surrogate solto faz Normalize lançar: nunca vira 500. Cai para minúsculas sem NFKC
        // (não casa com nenhum usuário e ainda gera um identificador estável para a contagem do lockout).
        return UnicodeSafe.TryNormalize(email.Trim(), out var normalized) ? normalized.ToLowerInvariant() : email.Trim().ToLowerInvariant();
    }

    /// <summary>Forma mínima: uma "@", local e domínio não vazios, sem espaço/controle, até 254 caracteres. Não substitui a confirmação por e-mail.</summary>
    public static bool IsPlausible(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > MaxLength)
        {
            return false;
        }

        var at = email.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
        {
            return false;
        }

        foreach (var c in email)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        return email.IndexOf('.', at + 1) > at + 1 && !email.EndsWith('.');
    }

    public static string LocalPart(string normalizedEmail)
    {
        ArgumentNullException.ThrowIfNull(normalizedEmail);
        var at = normalizedEmail.IndexOf('@', StringComparison.Ordinal);
        return at < 0 ? normalizedEmail : normalizedEmail[..at];
    }

}
