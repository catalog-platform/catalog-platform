using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>
/// Ação sensível (ADR a): exige reautenticação por senha RECENTE (<c>reauth_at_utc</c> do ticket, até <c>Auth:Reauth:Validity</c> = 5 min).
/// Sem ela: <c>401 AUTH_REAUTH_REQUIRED</c> (o cliente chama <c>POST /api/v1/session/reauth</c> e repete). Roda depois da autorização, então
/// quem não tem a permissão continua recebendo 403.
/// </summary>
public sealed class RecentReauthFilter(TimeProvider time, IOptions<AuthOptions> options) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var at = SessionClaims.ReadTimestamp(context.HttpContext.User, SessionClaims.ReauthAtUtc);
        var now = time.GetUtcNow();
        if (at is null || at > now.AddMinutes(1) || now - at.Value > options.Value.Reauth.Validity)
        {
            return ValueTask.FromResult<object?>(new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthReauthRequired)));
        }

        return next(context);
    }
}

public static class RecentReauthConventions
{
    public static TBuilder RequireRecentReauth<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<TBuilder, RecentReauthFilter>();
    }
}
