using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting("auth")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
public sealed class AuthController(ISender sender, IMapper mapper) : ControllerBase
{
    [HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Register(Register request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Login(Login request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(request, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(mapper.Map<LoginResponse>(result.Value));
        }
        return ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("confirm-email")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Confirm(ConfirmEmail request, CancellationToken cancellationToken) =>
        Execute(request, false, cancellationToken);

    [HttpPost("resend-confirmation")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Resend(ResendConfirmation request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("forgot-password")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Forgot(ForgotPassword request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Reset(ResetPassword request, CancellationToken cancellationToken) =>
        Execute(request, false, cancellationToken);

    private async Task<IActionResult> Execute(IRequest<Result> request, bool accepted, CancellationToken cancellationToken)
    {
        var result = await sender.Send(request, cancellationToken);
        if (result.IsSuccess)
        {
            return accepted ? Accepted() : NoContent();
        }
        return ApiProblem.FromError(result.Error!, HttpContext);
    }
}
