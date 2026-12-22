using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Queries.GetProjectById;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/projects")]
[Authorize]
public sealed class ProjectsController(ISender sender) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(CreatedProjectResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(
        [FromBody] CreateProjectRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new CreateProjectCommand(request.Name, request.Description),
            cancellationToken);

        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value }, new CreatedProjectResponse(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProjectResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery] int? offset,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetProjectsQuery(offset, pageSize), cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var list = result.Value;
        return Ok(new PagedResult<ProjectResponse>(
            list.Items.Select(ProjectResponse.From).ToArray(), list.Offset, list.PageSize, list.TotalCount));
    }

    [HttpGet("{id:guid}")]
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
        Response.Headers.ETag = FormatETag(project.RowVersion);

        return Ok(ProjectResponse.From(project));
    }

    [HttpPut("{id:guid}")]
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
        if (!TryReadIfMatch(out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var result = await sender.Send(
            new UpdateProjectCommand(id, request.Name, request.Description, expectedVersion),
            cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!TryReadIfMatch(out var expectedVersion))
        {
            return ApiProblem.FromError(
                Error.Validation("request.if_match.invalid", "If-Match must be a valid ETag."),
                HttpContext);
        }

        var result = await sender.Send(new DeleteProjectCommand(id, expectedVersion), cancellationToken);

        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
    }

    /// <summary>Returns false only when the header is present but malformed; absent means null.</summary>
    private bool TryReadIfMatch(out byte[]? version)
    {
        version = null;

        if (!Request.Headers.TryGetValue(HeaderNames.IfMatch, out var rawValues))
        {
            return true;
        }

        var raw = rawValues.ToString().Trim();
        if (raw.Length == 0)
        {
            return true;
        }

        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            raw = raw[1..^1];
        }

        try
        {
            version = Convert.FromBase64String(raw);
            return version.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string FormatETag(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";
}
