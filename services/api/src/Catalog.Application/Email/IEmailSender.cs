using System.Threading.Channels;

namespace Catalog.Application.Email;

/// <summary>Tipos de e-mail transacional da identidade (S5a). O texto final é do provedor/template (Q5); aqui só o tipo e os dados.</summary>
public enum EmailKind
{
    PasswordResetLink,
    PasswordChanged,
    MfaEnabled,
    MfaDisabled,
    MfaReplaced,
    GrantRequested,
    GrantEmergency,
    RecoveryCodeUsed,
    RecoveryCodesRegenerated,
    AccountLocked,
    SecondFactorLocked,
}

/// <summary>
/// Mensagem a enviar. <paramref name="Data"/> pode carregar segredo (o link de redefinição): NUNCA é registrada em log nem em evento,
/// e a implementação falsa só a guarda em memória (caixa de saída de teste).
/// </summary>
public sealed record EmailMessage(EmailKind Kind, string To, IReadOnlyDictionary<string, string> Data)
{
    public static EmailMessage Notice(EmailKind kind, string to) => new(kind, to, new Dictionary<string, string>());
}

/// <summary>
/// Porta de saída de e-mail. A implementação padrão é FALSA (caixa de saída em memória): produção está bloqueada até o provedor (Q5).
/// Quem chama NUNCA espera o envio: enfileira em <see cref="IEmailEnqueuer"/> e segue (resposta igual exista ou não a conta).
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Fila interna assíncrona entre a requisição e o envio. <see cref="TryEnqueue"/> nunca bloqueia nem lança.</summary>
public interface IEmailEnqueuer
{
    bool TryEnqueue(EmailMessage message);
}

public sealed class EmailChannel(int capacity = 1000) : IEmailEnqueuer
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(capacity)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false,
    });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public bool TryEnqueue(EmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.TryWrite(message);
    }
}
