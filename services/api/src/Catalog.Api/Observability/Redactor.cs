using System.Text.RegularExpressions;

namespace Catalog.Api.Observability;

/// <summary>Regras de redação de log (T13): nomes sensíveis e padrões de e-mail, telefone e token.</summary>
public static partial class Redactor
{
    public const string Mask = "[REDACTED]";

    private static readonly HashSet<string> SensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "email", "emailaddress", "phone", "phonenumber", "telefone", "celular", "whatsapp",
        "authorization", "cookie", "cookies", "setcookie", "xservicekey", "servicekey",
        "password", "senha", "token", "accesstoken", "refreshtoken", "secret", "apikey",
        "connectionstring", "body", "requestbody", "responsebody", "query", "querystring",
    };

    public static bool IsSensitiveName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        var normalized = name.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal);
        return SensitiveNames.Contains(normalized);
    }

    public static string Scrub(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
        {
            return value;
        }

        var result = EmailRegex().Replace(value, Mask);
        result = BearerRegex().Replace(result, "Bearer " + Mask);
        return PhoneRegex().Replace(result, Mask);
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, 200)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/=\-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?<![\w-])(?:\+?\d[\s().\-]{0,2}){10,13}(?![\w-])", RegexOptions.CultureInvariant, 200)]
    private static partial Regex PhoneRegex();
}
