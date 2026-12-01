using System.Security.Claims;
using Catalog.Application.Auth;
using Catalog.Application.Errors;
using Catalog.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Api.Http;

/// <summary>2º fator RECENTE (<c>mfa_at_utc</c> até <c>Auth:Platform:MfaRecent</c>, 10 min) para ação de plataforma. Sem ele: <c>401 AUTH_MFA_REQUIRED</c>.</summary>
public sealed class MfaRecentFilter(TimeProvider time, IOptions<AuthOptions> options) : IEndpointFilter
{
    public static bool IsRecent(ClaimsPrincipal? user, DateTimeOffset now, TimeSpan window)
    {
        var at = SessionClaims.ReadTimestamp(user, SessionClaims.MfaAtUtc);
        return at is not null && at <= now.AddMinutes(1) && now - at.Value <= window;
    }

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        return IsRecent(context.HttpContext.User, time.GetUtcNow(), options.Value.Platform.MfaRecent)
            ? next(context)
            : ValueTask.FromResult<object?>(new ProblemResult(ErrorCatalog.Get(ErrorCodes.AuthMfaRequired)));
    }
}

/// <summary>Limite por USUÁRIO das mutações administrativas (<c>Auth:Mutations:PerUserPerMinute</c>): excedente = <c>429 RATE_LIMITED</c> com <c>Retry-After</c>.</summary>
public sealed class MutationRateLimitFilter(AuthAbuseLimiter limiter) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (Guid.TryParse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && !limiter.TryAcquireMutation(userId, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return ValueTask.FromResult<object?>(new ProblemResult(ErrorCatalog.Get(ErrorCodes.RateLimited)));
        }

        return next(context);
    }
}

public static class PlatformConventions
{
    public static TBuilder RequireRecentMfa<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<TBuilder, MfaRecentFilter>();
    }

    public static TBuilder LimitMutations<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<TBuilder, MutationRateLimitFilter>();
    }
}
