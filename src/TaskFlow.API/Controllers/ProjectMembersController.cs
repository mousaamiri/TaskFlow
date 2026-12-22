using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Members.Commands.AddProjectMember;
using TaskFlow.Application.Projects.Members.Commands.ChangeProjectMemberRole;
using TaskFlow.Application.Projects.Members.Commands.DeactivateProjectMember;
using TaskFlow.Application.Projects.Members.Queries.GetProjectMembers;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Controllers;

/// <summary>Thin project-membership endpoints. The Application use cases enforce the global capability and
/// the local management scope; controllers only translate HTTP.</summary>
[ApiController]
[Route("api/projects/{projectId:guid}/members")]
[Authorize]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class ProjectMembersController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PermissionPolicyNames.MembersManage)]
    [ProducesResponseType(typeof(PagedResult<ProjectMemberResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> List(
        Guid projectId,
        [FromQuery] int? offset,
        [FromQuery] int? pageSize,
        [FromQuery] bool? isActive,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetProjectMembersQuery(projectId, offset, pageSize, isActive),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var list = result.Value;
        return Ok(mapper.Map<PagedResult<ProjectMemberResponse>>(list));
    }

    [HttpPost]
    [Authorize(Policy = PermissionPolicyNames.MembersManage)]
    [ProducesResponseType(typeof(CreatedProjectMemberResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> Add(
        Guid projectId,
        [FromBody] AddProjectMemberRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<AddProjectMemberCommand>(request) with
        {
            ProjectId = projectId,
            ExpectedRowVersion = expectedVersion,
        };
        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess
            ? Created($"/api/projects/{projectId}/members", new CreatedProjectMemberResponse(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPut("{userId:guid}/role")]
    [Authorize(Policy = PermissionPolicyNames.MembersManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> ChangeRole(
        Guid projectId,
        Guid userId,
        [FromBody] ChangeProjectMemberRoleRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<ChangeProjectMemberRoleCommand>(request) with
        {
            ProjectId = projectId,
            UserId = userId,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("{userId:guid}")]
    [Authorize(Policy = PermissionPolicyNames.MembersManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> Deactivate(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var result = await sender.Send(
            new DeactivateProjectMemberCommand(projectId, userId, expectedVersion),
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }
}
