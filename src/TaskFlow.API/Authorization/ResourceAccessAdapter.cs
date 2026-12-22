using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;

namespace TaskFlow.API.Authorization;

/// <summary>
/// Outer adapter for <see cref="IResourceAccess"/>. It uses the validated principal and the server-loaded
/// resource to ask ASP.NET authorization; without a trusted principal the decision is denied. Non-HTTP
/// callers must supply the same trusted identity or they are denied too.
/// </summary>
public sealed class ResourceAccessAdapter(
    IHttpContextAccessor httpContextAccessor,
    IAuthorizationService authorizationService) : IResourceAccess
{
    public async Task<ResourceAccessDecision> AuthorizeAsync(
        ResourceAccessRequest request,
        CancellationToken cancellationToken)
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return ResourceAccessDecision.Denied(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."));
        }

        var result = await authorizationService.AuthorizeAsync(
            principal,
            new ResourceAuthorizationResource(request),
            new ResourceAuthorizationRequirement(request.Operation));
        if (result.Succeeded)
        {
            return ResourceAccessDecision.Allowed();
        }

        var decision = ResourceAccessRules.Decide(request);
        return decision.IsAllowed
            ? ResourceAccessDecision.Denied(
                Error.Forbidden(
                    "resource.forbidden",
                    "You are not allowed to perform this operation on this resource."))
            : decision;
    }
}
