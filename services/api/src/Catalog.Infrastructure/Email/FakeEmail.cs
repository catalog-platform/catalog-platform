using Catalog.Application.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Catalog.Infrastructure.Email;

/// <summary>
/// Caixa de saída em memória da implementação FALSA de e-mail (F2-01: sem provedor; produção bloqueada até a Q5). Limitada: as mais
/// antigas saem. Só os testes e o desenvolvimento local leem aqui; o conteúdo (links, tokens) nunca vai para log nem para o banco.
/// </summary>
public sealed class EmailOutbox
{
    private readonly Lock _gate = new();
    private readonly List<EmailMessage> _messages = [];

    public const int Capacity = 500;

    public IReadOnlyList<EmailMessage> Messages
    {
        get
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }
    }

    public void Add(EmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate)
        {
            _messages.Add(message);
            if (_messages.Count > Capacity)
            {
                _messages.RemoveAt(0);
            }
        }
    }
}

/// <summary>Implementação falsa: guarda na caixa de saída e registra SÓ o tipo (sem destinatário, sem dados).</summary>
public sealed class FakeEmailSender(EmailOutbox outbox, ILogger<FakeEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        outbox.Add(message);
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("E-mail simulado enfileirado ({EmailKind}).", message.Kind);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Consome a fila e chama o <see cref="IEmailSender"/> fora da requisição: a resposta nunca espera o envio (nem a falha dele).
/// Falha de envio é registrada sem destinatário nem dados e a mensagem é descartada (sem retry: a porta real decide, Q5).
/// </summary>
public sealed class EmailDispatchService(EmailChannel queue, IServiceScopeFactory scopes, ILogger<EmailDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message, stoppingToken).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // o despachante nunca morre por falha de um envio
                catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    logger.LogWarning("Falha ao enviar e-mail ({EmailKind}, {ExceptionType}).", message.Kind, ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // encerramento
        }
    }
}
