using Catalog.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Catalog.Cli;

/// <summary>
/// CLI de plataforma (fora da API). <c>create-user --email EMAIL [--operator]</c> cria um usuário JÁ CONFIRMADO, com a senha pela
/// política (NFKC, 12 a 256). A senha entra só por stdin (linha) ou prompt sem eco: NUNCA por argumento, e jamais é impressa ou registrada.
/// </summary>
public static class CliApp
{
    public const string Usage = "uso: catalog-cli create-user --email EMAIL [--operator]   (a senha é lida de stdin ou do prompt)";

    public static async Task<int> RunAsync(
        string[] args,
        TextReader input,
        TextWriter output,
        TextWriter error,
        IConfiguration configuration,
        bool inputRedirected,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(configuration);

        if (args.Length == 0 || args[0] != "create-user")
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        string? email = null;
        var isOperator = false;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--email" when i + 1 < args.Length:
                    email = args[++i];
                    break;
                case "--operator":
                    isOperator = true;
                    break;
                default:
                    // Qualquer outra coisa (inclusive --password): recusada sem eco do valor.
                    await error.WriteLineAsync("Argumento não aceito. A senha nunca é argumento. " + Usage).ConfigureAwait(false);
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var senha = await ReadPasswordAsync(input, output, inputRedirected).ConfigureAwait(false);
        if (senha is null)
        {
            await error.WriteLineAsync("Senha não informada.").ConfigureAwait(false);
            return 2;
        }

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddCatalogIdentityCore();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<UserProvisioningService>()
            .CreateConfirmedAsync(email, senha, isOperator, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            await error.WriteLineAsync("Não foi possível criar o usuário: " + result.Error!.Message).ConfigureAwait(false);
            foreach (var (field, messages) in result.Error.FieldErrors ?? new Dictionary<string, string[]>())
            {
                foreach (var message in messages)
                {
                    await error.WriteLineAsync($"  {field}: {message}").ConfigureAwait(false);
                }
            }

            return 1;
        }

        await output.WriteLineAsync($"Usuário criado e confirmado: {result.Value}" + (isOperator ? " (operador de plataforma; cadastre o MFA antes do primeiro uso)" : string.Empty)).ConfigureAwait(false);
        return 0;
    }

    private static async Task<string?> ReadPasswordAsync(TextReader input, TextWriter output, bool inputRedirected)
    {
        if (inputRedirected)
        {
            var line = await input.ReadLineAsync().ConfigureAwait(false);
            return string.IsNullOrEmpty(line) ? null : line;
        }

        var first = PromptHidden(output, "Senha: ");
        var second = PromptHidden(output, "Repita a senha: ");
        return first.Length > 0 && string.Equals(first, second, StringComparison.Ordinal) ? first : null;
    }

    private static string PromptHidden(TextWriter output, string label)
    {
        output.Write(label);
        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                output.WriteLine();
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }
}
