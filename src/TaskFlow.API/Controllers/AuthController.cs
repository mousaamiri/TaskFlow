using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TaskFlow.API.Common;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
[ProducesResponseType(StatusCodes.Status429TooManyRequests)]
public sealed class AuthController(ISender sender) : ControllerBase
{
    [HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Register(Register request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("login")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Login(Login request, CancellationToken cancellationToken) =>
        Execute(request, false, cancellationToken);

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
        if (result.Error!.Code == "auth.denied")
        {
            return Unauthorized(ApiProblem.Create(401, result.Error.Code, result.Error.Message, HttpContext));
        }
        return ApiProblem.FromError(result.Error, HttpContext);
    }
}
