using System.Text;

namespace Catalog.Domain.Authentication;

/// <summary>
/// Política de senha (ADR-0003 a, I1): NFKC, 12 a 256 caracteres, sem regras de composição, bloqueio de senhas comuns
/// e da própria identidade (e-mail). Função pura; o mesmo texto normalizado é o que se faz hash e verifica.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 256;

    public const string TooShort = "A senha precisa ter ao menos 12 caracteres.";
    public const string TooLong = "A senha pode ter no máximo 256 caracteres.";
    public const string TooCommon = "Essa senha é muito comum. Escolha outra.";
    public const string InvalidCharacters = "A senha contém caracteres inválidos.";
    public const string ContainsIdentity = "A senha não pode conter o seu e-mail.";

    // Senhas comuns com 12+ caracteres (as menores já caem no mínimo). Lista local e curta; ampliar sem mudar o contrato.
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "123456789012", "1234567890123", "12345678901234", "111111111111", "000000000000", "123123123123",
        "password1234", "password12345", "passw0rd1234", "p@ssw0rd1234", "qwertyuiop12", "qwertyuiopas", "qwertyuiop123",
        "qwerty123456", "qwerty1234567", "1q2w3e4r5t6y", "1qaz2wsx3edc", "zaq12wsxcde3", "asdfghjkl123", "asdfghjklçç1",
        "abcdefghijkl", "abcd12345678", "abc123456789", "iloveyou1234", "iloveyou12345", "letmein12345", "welcome12345",
        "administrator", "adminadmin123", "admin1234567", "changeme1234", "senha1234567", "senha12345678", "senhasenha123",
        "minhasenha123", "minhasenha1234", "mudar1234567", "brasil123456", "brasileiro123", "flamengo1234", "corinthians1",
        "123mudar1234", "novasenha1234", "senhasegura12", "catalog123456", "empadas123456", "passwordpassword", "aaaaaaaaaaaa",
    };

    /// <summary>NFKC. Em modo de globalização invariante isto seria um no-op para texto não-ASCII (o startup verifica).</summary>
    public static string Normalize(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        // Entrada inválida (U+FFFE, surrogate solto) não normaliza: devolve o texto cru, que a política recusa (InvalidCharacters)
        // e que, numa verificação de login, simplesmente não confere com hash algum.
        return UnicodeSafe.TryNormalize(password, out var normalized) ? normalized : password;
    }

    /// <summary>Devolve as mensagens públicas de violação (vazio = senha aceita). <paramref name="normalizedEmail"/> pode ser nulo.</summary>
    public static IReadOnlyList<string> Validate(string? password, string? normalizedEmail)
    {
        if (password is null)
        {
            return [TooShort];
        }

        if (!UnicodeSafe.TryNormalize(password, out var normalized))
        {
            return [InvalidCharacters];
        }

        var length = normalized.EnumerateRunes().Count();
        var errors = new List<string>();
        if (length < MinLength)
        {
            errors.Add(TooShort);
        }

        if (length > MaxLength)
        {
            errors.Add(TooLong);
        }

        if (Common.Contains(normalized.ToLowerInvariant()) || new HashSet<char>(normalized).Count == 1)
        {
            errors.Add(TooCommon);
        }

        if (!string.IsNullOrEmpty(normalizedEmail))
        {
            var lower = normalized.ToLowerInvariant();
            var local = EmailNormalizer.LocalPart(normalizedEmail);
            if (lower.Contains(normalizedEmail, StringComparison.Ordinal) || (local.Length >= 4 && lower.Contains(local, StringComparison.Ordinal)))
            {
                errors.Add(ContainsIdentity);
            }
        }

        return errors;
    }

    /// <summary>Verdadeiro se o NFKC está de fato disponível neste processo (ICU presente).</summary>
    public static bool NormalizationAvailable() => string.Equals("ｆ".Normalize(NormalizationForm.FormKC), "f", StringComparison.Ordinal);
}
