using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Authorization;

namespace TaskFlow.API.Authorization;

/// <summary>
/// Evaluates the shared Application access matrix for a server-loaded resource. It never calls the
/// <c>IResourceAccess</c> adapter again, so there is no circular access path and one matrix serves both
/// HTTP and non-HTTP callers.
/// </summary>
internal sealed class ResourceAuthorizationHandler
    : AuthorizationHandler<ResourceAuthorizationRequirement, ResourceAuthorizationResource>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ResourceAuthorizationRequirement requirement,
        ResourceAuthorizationResource resource)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        var decision = ResourceAccessRules.Decide(
            resource.Request with { Operation = requirement.Operation });
        if (decision.IsAllowed)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
