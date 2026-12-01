using Microsoft.Extensions.Configuration;

namespace Catalog.Cli;

internal static class CliEntry
{
    // Configuração só por variável de ambiente (ConnectionStrings__CatalogAuth, Auth__IdentifierHmacKey): nada de segredo em argumento.
    public static async Task<int> Main(string[] args)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        return await CliApp.RunAsync(args, Console.In, Console.Out, Console.Error, configuration, Console.IsInputRedirected, CancellationToken.None).ConfigureAwait(false);
    }
}
