namespace Catalog.Api.Configuration;

/// <summary>Lista explícita de hosts aceitos (chave <c>AllowedHosts</c>, separada por ponto e vírgula).</summary>
public sealed class AllowedHostsOptions
{
    public IReadOnlyList<string> Hosts { get; set; } = [];

    public static IReadOnlyList<string> Parse(string? raw) =>
        (raw ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();

    /// <summary>Aceita host exato ou curinga de subdomínio (<c>*.exemplo.com</c>). <c>*</c> sozinho não é aceito.</summary>
    public bool IsAllowed(string? hostHeader)
    {
        var host = ExtractHost(hostHeader);
        if (host.Length == 0)
        {
            return false;
        }

        foreach (var entry in Hosts)
        {
            if (entry.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = entry[1..];
                if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && host.Length > suffix.Length)
                {
                    return true;
                }
            }
            else if (string.Equals(entry, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return string.Empty;
        }

        var value = hostHeader.Trim();
        if (value.StartsWith('['))
        {
            var end = value.IndexOf(']', StringComparison.Ordinal);
            return end < 0 ? string.Empty : value[..(end + 1)];
        }

        var colon = value.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? value : value[..colon];
    }
}
