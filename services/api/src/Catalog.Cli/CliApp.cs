using Catalog.Application.Email;
using Catalog.Domain.Authentication;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Catalog.Cli;

/// <summary>
/// CLI de plataforma (fora da API). <c>create-user --email EMAIL [--operator]</c> cria um usuário JÁ CONFIRMADO, com a senha pela
/// política (NFKC, 12 a 256). A senha entra só por stdin (linha) ou prompt sem eco: NUNCA por argumento, e jamais é impressa ou registrada.
/// <c>enroll-mfa --email EMAIL [--replace]</c> cadastra o 2º fator (TOTP) de uma conta — o ÚNICO caminho de cadastro do operador (a API
/// nunca dá sessão a operador sem 2º fator): imprime o segredo e a URI otpauth UMA vez em stdout, lê o primeiro código e, confirmado, imprime
/// os códigos de recuperação UMA vez. Segredo e códigos nunca vão a argumento, log nem arquivo.
/// </summary>
public static class CliApp
{
    public const string Usage = "uso: catalog-cli create-user --email EMAIL [--operator]   (a senha é lida de stdin ou do prompt)\n"
        + "     catalog-cli enroll-mfa --email EMAIL [--replace]   (o segredo e os códigos de recuperação saem UMA vez em stdout)";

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

        if (args.Length > 0 && args[0] == "enroll-mfa")
        {
            return await EnrollMfaAsync(args, input, output, error, configuration, cancellationToken).ConfigureAwait(false);
        }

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

    private static async Task<int> EnrollMfaAsync(
        string[] args, TextReader input, TextWriter output, TextWriter error, IConfiguration configuration, CancellationToken cancellationToken)
    {
        string? email = null;
        var replace = false;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--email" when i + 1 < args.Length:
                    email = args[++i];
                    break;
                case "--replace":
                    replace = true;
                    break;
                default:
                    // Segredo e código nunca são argumento: qualquer outra coisa é recusada sem eco do valor.
                    await error.WriteLineAsync("Argumento não aceito. Segredos nunca são argumento. " + Usage).ConfigureAwait(false);
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            await error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton<IEmailEnqueuer>(sp => new DirectEmailEnqueuer(sp));
        services.AddCatalogIdentityCore();
        services.AddCatalogDataProtection();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        try
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var mfa = scope.ServiceProvider.GetRequiredService<MfaService>();
            var user = await users.FindByEmailAsync(EmailNormalizer.Normalize(email)).ConfigureAwait(false);
            if (user is not { EmailConfirmed: true, IsActive: true })
            {
                await error.WriteLineAsync("Usuário não encontrado, não confirmado ou desativado.").ConfigureAwait(false);
                return 1;
            }

            if (user.TwoFactorEnabled && !replace)
            {
                await error.WriteLineAsync("O 2º fator já está ativo. Use --replace para substituí-lo (derruba as sessões e invalida os códigos de recuperação).").ConfigureAwait(false);
                return 1;
            }

            // Troca atômica: o segredo novo fica só em memória até o código bater; erro de digitação não apaga o 2º fator antigo
            // nem conta no lockout do titular.
            var started = mfa.NewSecretForCli(user, out var secret);
            await output.WriteLineAsync("Cadastre no aplicativo autenticador (mostrado UMA vez; não é guardado em texto em lugar nenhum):").ConfigureAwait(false);
            await output.WriteLineAsync("  segredo (base32): " + started.Secret).ConfigureAwait(false);
            await output.WriteLineAsync("  URI otpauth:      " + started.OtpAuthUri).ConfigureAwait(false);
            await output.WriteAsync("Digite o código de 6 dígitos que o aplicativo mostra: ").ConfigureAwait(false);
            var code = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);

            var recoveryCodes = await mfa.ActivateFromCliAsync(user, secret, code, "cli", cancellationToken).ConfigureAwait(false);
            if (recoveryCodes is null)
            {
                await error.WriteLineAsync("Código inválido. Nada foi alterado (o 2º fator anterior, se havia, segue valendo); rode o comando de novo.").ConfigureAwait(false);
                return 1;
            }

            await output.WriteLineAsync().ConfigureAwait(false);
            await output.WriteLineAsync("2º fator ativo. Códigos de recuperação (mostrados UMA vez; cada um vale uma única vez):").ConfigureAwait(false);
            foreach (var recovery in recoveryCodes)
            {
                await output.WriteLineAsync("  " + recovery).ConfigureAwait(false);
            }

            return 0;
        }
#pragma warning disable CA1031 // a CLI nunca imprime a mensagem de uma exceção (poderia carregar configuração); só o tipo
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or Npgsql.NpgsqlException or OptionsValidationException)
#pragma warning restore CA1031
        {
            await error.WriteLineAsync($"Falha de configuração ou de banco ({ex.GetType().Name}). Confira as variáveis de ambiente (ConnectionStrings__CatalogAuth, Auth__IdentifierHmacKey, DataProtection__Ring, DataProtection__MasterKey).").ConfigureAwait(false);
            return 1;
        }
    }

    /// <summary>A CLI não tem despachante em segundo plano: envia direto pela porta <see cref="IEmailSender"/> (hoje a falsa; o aviso ao titular já usa o provedor quando houver).</summary>
    private sealed class DirectEmailEnqueuer(IServiceProvider services) : IEmailEnqueuer
    {
        public bool TryEnqueue(EmailMessage message)
        {
            using var scope = services.CreateScope();
            scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message, CancellationToken.None).GetAwaiter().GetResult();
            return true;
        }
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
