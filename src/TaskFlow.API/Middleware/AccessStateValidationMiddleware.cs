using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.API.Middleware;

/// <summary>
/// Validates access-token freshness against live account state after the framework has authenticated the JWT.
/// It reads the already-validated principal (it never re-parses the token) and rejects tokens whose access
/// version no longer matches, or whose account is missing, inactive or unconfirmed, with 401. Database or
/// infrastructure failures are allowed to propagate so the request fails with 500 instead of being
/// misreported as an invalid credential.
/// </summary>
internal sealed class AccessStateValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        IAccessStateReader accessStateReader,
        TimeProvider timeProvider)
    {
        var endpoint = context.GetEndpoint();
        var isPublic = endpoint is null
            || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;

        if (!isPublic && context.User.Identity?.IsAuthenticated == true)
        {
            if (!AccessVersionClaimValidator.TryRead(context.User, out var tokenVersion)
                || !SessionIdClaimValidator.TryRead(context.User, out var sessionId)
                || !TryGetUserId(context.User, out var userId))
            {
                Reject(context);
                return;
            }

            var state = await accessStateReader.GetWithSessionAsync(userId, sessionId, context.RequestAborted);
            if (state is null
                || !state.IsActive
                || !state.IsEmailConfirmed
                || state.AccessVersion != tokenVersion
                || state.SessionUserId != userId
                || state.SessionRevoked
                || state.SessionExpiresAtUtc <= timeProvider.GetUtcNow()
                || state.SessionAccessVersionAtLogin != tokenVersion
                || (state.HasPrivilegedRole && !state.SessionTwoFactorVerified))
            {
                Reject(context);
                return;
            }
        }

        await next(context);
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var value = principal.FindFirst(CustomClaimTypes.Subject)?.Value;
        return Guid.TryParse(value, out userId) && userId != Guid.Empty;
    }

    private static void Reject(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers["WWW-Authenticate"] = "Bearer";
    }
}
