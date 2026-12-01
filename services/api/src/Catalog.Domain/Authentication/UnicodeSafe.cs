using System.Text;

namespace Catalog.Domain.Authentication;

/// <summary>NFKC que não lança: <c>string.Normalize</c> dá <see cref="ArgumentException"/> para U+FFFE, U+FFFF, não-caracteres e surrogates soltos.</summary>
public static class UnicodeSafe
{
    public static bool TryNormalize(string value, out string normalized)
    {
        ArgumentNullException.ThrowIfNull(value);
        try
        {
            normalized = value.Normalize(NormalizationForm.FormKC);
            return true;
        }
        catch (ArgumentException)
        {
            normalized = string.Empty;
            return false;
        }
    }
}
