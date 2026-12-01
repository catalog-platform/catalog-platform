using Catalog.Application.Auth;

namespace Catalog.Application.Email;

/// <summary>
/// Avisos de segurança por e-mail ao titular (ADR a, I11): enfileira e segue, NUNCA espera o envio. O aviso de bloqueio é limitado
/// (um por identificador por hora) para não virar canal de spam contra a vítima de quem provoca o bloqueio.
/// </summary>
public sealed class SecurityNotifier(IEmailEnqueuer queue, AuthAbuseLimiter limiter)
{
    public void Notice(EmailKind kind, string? to)
    {
        if (!string.IsNullOrWhiteSpace(to))
        {
            queue.TryEnqueue(EmailMessage.Notice(kind, to));
        }
    }

    public void LockNotice(EmailKind kind, string? to, byte[] identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        if (!string.IsNullOrWhiteSpace(to) && limiter.TryAcquireLockNotice(kind + ":" + Convert.ToHexString(identifier)))
        {
            queue.TryEnqueue(EmailMessage.Notice(kind, to));
        }
    }

    /// <summary>Convite do primeiro owner (S5c): o link carrega o token, que só existe no e-mail.</summary>
    public void OwnerInvitation(string to, string link)
    {
        ArgumentException.ThrowIfNullOrEmpty(to);
        ArgumentException.ThrowIfNullOrEmpty(link);
        queue.TryEnqueue(new EmailMessage(EmailKind.OwnerInvitation, to, new Dictionary<string, string> { ["link"] = link }));
    }

    public void ResetLink(string to, string link)
    {
        ArgumentException.ThrowIfNullOrEmpty(to);
        ArgumentException.ThrowIfNullOrEmpty(link);
        queue.TryEnqueue(new EmailMessage(EmailKind.PasswordResetLink, to, new Dictionary<string, string> { ["link"] = link }));
    }
}
