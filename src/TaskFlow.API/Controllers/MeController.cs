using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Auth.GetCurrentUser;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac.Queries;
using TaskFlow.Application.Tasks.Queries.GetMyTasks;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/me")]
public sealed class MeController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetCurrentUserQuery(), cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<MeResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("permissions")]
    [Authorize]
    [ProducesResponseType(typeof(MePermissionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> GetPermissions(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetCurrentUserPermissionsQuery(), cancellationToken);
        return result.IsSuccess
            ? Ok(new MePermissionsResponse(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("tasks")]
    [Authorize(Policy = TaskFlow.Application.Rbac.PermissionPolicyNames.TasksRead)]
    [ProducesResponseType(typeof(PagedResult<TaskResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> GetMyTasks(
        [FromQuery] int? offset,
        [FromQuery] int? pageSize,
        [FromQuery] string? search,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetMyTasksQuery(offset, pageSize, search, status),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var list = result.Value;
        return Ok(mapper.Map<PagedResult<TaskResponse>>(list));
    }
}
