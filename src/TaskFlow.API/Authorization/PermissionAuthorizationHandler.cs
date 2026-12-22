using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Authorization;

/// <summary>
/// Bridges the ASP.NET permission policy to the existing live <see cref="IPermissionService"/>. The actor
/// identity comes from the validated principal; token roles/permissions are never trusted.
/// </summary>
internal sealed class PermissionAuthorizationHandler(IPermissionService permissions)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var cancellationToken = context.Resource is HttpContext httpContext
            ? httpContext.RequestAborted
            : CancellationToken.None;
        var decision = await permissions.EvaluateCurrentActorAsync(
            requirement.PermissionCode,
            cancellationToken);

        if (decision.IsAllowed)
        {
            context.Succeed(requirement);
        }
    }
}
