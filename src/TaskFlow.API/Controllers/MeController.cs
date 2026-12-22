using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Auth.GetCurrentUser;
using TaskFlow.Application.Rbac.Queries;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/me")]
public sealed class MeController(ISender sender) : ControllerBase
{
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetCurrentUserQuery(), cancellationToken);
        return result.IsSuccess
            ? Ok(MeResponse.From(result.Value))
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
}
