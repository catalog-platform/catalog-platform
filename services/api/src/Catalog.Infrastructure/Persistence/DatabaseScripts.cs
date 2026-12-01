using System.Reflection;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Scripts SQL embutidos. <c>RolesSql</c> é o bootstrap rodado por um administrador antes da migration.</summary>
public static class DatabaseScripts
{
    public static string RolesSql => Read("roles.sql");

    internal static string Read(string fileName)
    {
        var assembly = typeof(DatabaseScripts).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
