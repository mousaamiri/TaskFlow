using Microsoft.AspNetCore.Authorization;
using Microsoft.Net.Http.Headers;

namespace TaskFlow.API.Middleware;

/// <summary>
/// Public endpoints such as login and refresh must not be influenced by a stale bearer header. Removing the
/// header before authentication keeps those routes anonymous, including for identity-bound antiforgery tokens.
/// </summary>
internal sealed class AnonymousEndpointAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            context.Request.Headers.Remove(HeaderNames.Authorization);
        }

        await next(context);
    }
}
