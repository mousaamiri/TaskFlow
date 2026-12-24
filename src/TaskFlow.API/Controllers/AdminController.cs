using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Accounts;
using TaskFlow.Application.Rbac.Commands;
using TaskFlow.Application.Rbac.Queries;

namespace TaskFlow.API.Controllers;

/// <summary>
/// Thin RBAC administration endpoints. Every action is authenticated; the Application use cases enforce the
/// required global capability, target-scope rules and step-up assurance.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class AdminController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpGet("roles")]
    [ProducesResponseType(typeof(IReadOnlyList<RoleResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListRoles(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetRolesQuery(), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<IReadOnlyList<RoleResponse>>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("permissions")]
    [ProducesResponseType(typeof(IReadOnlyList<PermissionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListPermissions(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetPermissionsQuery(), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<IReadOnlyList<PermissionResponse>>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("roles/{roleId:guid}/permissions")]
    [ProducesResponseType(typeof(RolePermissionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetRolePermissions(Guid roleId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetRolePermissionsQuery(roleId), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<RolePermissionsResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPut("roles/{roleId:guid}/permissions/{code}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> AddRolePermission(Guid roleId, string code, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AddRolePermissionCommand(roleId, code), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("roles/{roleId:guid}/permissions/{code}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> RemoveRolePermission(Guid roleId, string code, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RemoveRolePermissionCommand(roleId, code), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("users/{userId:guid}/roles")]
    [ProducesResponseType(typeof(UserRolesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetUserRoles(Guid userId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetUserRolesQuery(userId), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<UserRolesResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("users/{userId:guid}/permissions")]
    [ProducesResponseType(typeof(UserPermissionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetUserPermissions(Guid userId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetUserPermissionsQuery(userId), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<UserPermissionsResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPut("users/{userId:guid}/roles/{roleId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> AssignRole(Guid userId, Guid roleId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AssignRoleCommand(userId, roleId), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("users/{userId:guid}/roles/{roleId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RemoveRole(Guid userId, Guid roleId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RemoveRoleCommand(userId, roleId), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("users/{userId:guid}/grants")]
    [ProducesResponseType(typeof(GrantResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> CreateGrant(
        Guid userId,
        [FromBody] CreateGrantRequest request,
        CancellationToken cancellationToken)
    {
        var command = mapper.Map<CreateGrantCommand>(request) with { UserId = userId };
        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess
            ? Created($"/api/admin/users/{userId}/grants", mapper.Map<GrantResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("users/{userId:guid}/grants")]
    [ProducesResponseType(typeof(UserGrantsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> ListGrants(Guid userId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetUserGrantsQuery(userId), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<UserGrantsResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("users/{userId:guid}/grants/{grantId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RevokeGrant(Guid userId, Guid grantId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RevokeGrantCommand(userId, grantId), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("users/{userId:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> DeactivateUser(Guid userId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeactivateAccountCommand(userId), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("users/{userId:guid}/reactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> ReactivateUser(Guid userId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ReactivateAccountCommand(userId), cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }
}
