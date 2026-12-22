using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;
using TaskFlow.Application.Tasks.Commands.AssignTask;
using TaskFlow.Application.Tasks.Commands.ChangeTaskStatus;
using TaskFlow.Application.Tasks.Commands.CreateTask;
using TaskFlow.Application.Tasks.Commands.ReopenTask;
using TaskFlow.Application.Tasks.Commands.UpdateTask;
using TaskFlow.Application.Tasks.Queries.GetProjectTasks;
using TaskFlow.Application.Tasks.Queries.GetTaskById;

namespace TaskFlow.API.Controllers;

/// <summary>Thin project-task endpoints. Every task is loaded by both project id and task id so a task id
/// from another project is always 404 under the wrong parent.</summary>
[ApiController]
[Route("api/projects/{projectId:guid}/tasks")]
[Authorize]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class ProjectTasksController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PermissionPolicyNames.TasksRead)]
    [ProducesResponseType(typeof(PagedResult<TaskResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> List(
        Guid projectId,
        [FromQuery] int? offset,
        [FromQuery] int? pageSize,
        [FromQuery] string? search,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetProjectTasksQuery(projectId, offset, pageSize, search, status),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var list = result.Value;
        return Ok(mapper.Map<PagedResult<TaskResponse>>(list));
    }

    [HttpPost]
    [Authorize(Policy = PermissionPolicyNames.TasksCreate)]
    [ProducesResponseType(typeof(CreatedTaskResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Create(
        Guid projectId,
        [FromBody] CreateTaskRequest request,
        CancellationToken cancellationToken)
    {
        var command = mapper.Map<CreateTaskCommand>(request) with { ProjectId = projectId };
        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(
                nameof(GetById),
                new { projectId, taskId = result.Value },
                new CreatedTaskResponse(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet("{taskId:guid}")]
    [Authorize(Policy = PermissionPolicyNames.TasksRead)]
    [ProducesResponseType(typeof(TaskResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetById(Guid projectId, Guid taskId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetTaskByIdQuery(projectId, taskId), cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        Response.Headers.ETag = ETagHelper.Format(result.Value.RowVersion);
        return Ok(mapper.Map<TaskResponse>(result.Value));
    }

    [HttpPut("{taskId:guid}")]
    [Authorize(Policy = PermissionPolicyNames.TasksUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> Update(
        Guid projectId,
        Guid taskId,
        [FromBody] UpdateTaskRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<UpdateTaskCommand>(request) with
        {
            ProjectId = projectId,
            TaskId = taskId,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPut("{taskId:guid}/status")]
    [Authorize(Policy = PermissionPolicyNames.TasksUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> ChangeStatus(
        Guid projectId,
        Guid taskId,
        [FromBody] ChangeTaskStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<ChangeTaskStatusCommand>(request) with
        {
            ProjectId = projectId,
            TaskId = taskId,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPut("{taskId:guid}/assignee")]
    [Authorize(Policy = PermissionPolicyNames.TasksAssign)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> Assign(
        Guid projectId,
        Guid taskId,
        [FromBody] AssignTaskRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<AssignTaskCommand>(request) with
        {
            ProjectId = projectId,
            TaskId = taskId,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("{taskId:guid}/reopen")]
    [Authorize(Policy = PermissionPolicyNames.TasksUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired, "application/problem+json")]
    public async Task<IActionResult> Reopen(
        Guid projectId,
        Guid taskId,
        [FromBody] ReopenTaskRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<ReopenTaskCommand>(request) with
        {
            ProjectId = projectId,
            TaskId = taskId,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }
}
