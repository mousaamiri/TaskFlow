using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Queries.GetProjectById;
using TaskFlow.Application.Projects.Queries.GetProjects;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/projects")]
[Authorize]
public sealed class ProjectsController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = PermissionPolicyNames.ProjectsCreate)]
    [ProducesResponseType(typeof(CreatedProjectResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> Create(
        [FromBody] CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            mapper.Map<CreateProjectCommand>(request),
            cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value }, new CreatedProjectResponse(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet]
    [Authorize(Policy = PermissionPolicyNames.ProjectsRead)]
    [ProducesResponseType(typeof(PagedResult<ProjectResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> List(
        [FromQuery] int? offset,
        [FromQuery] int? pageSize,
        [FromQuery] string? search,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetProjectsQuery(offset, pageSize, search), cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var list = result.Value;
        return Ok(mapper.Map<PagedResult<ProjectResponse>>(list));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.ProjectsRead)]
    [ProducesResponseType(typeof(ProjectResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetProjectByIdQuery(id), cancellationToken);

        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var project = result.Value;
        Response.Headers.ETag = ETagHelper.Format(project.RowVersion);

        return Ok(mapper.Map<ProjectResponse>(project));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.ProjectsUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateProjectRequest request,
        CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var command = mapper.Map<UpdateProjectCommand>(request) with
        {
            Id = id,
            ExpectedRowVersion = expectedVersion,
        };

        var result = await sender.Send(
            command,
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.ProjectsDelete)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!ETagHelper.TryReadIfMatch(Request, out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var result = await sender.Send(new DeleteProjectCommand(id, expectedVersion), cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

}
