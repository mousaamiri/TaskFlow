using MapsterMapper;
using MediatR;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TaskFlow.API.Authentication;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;

namespace TaskFlow.API.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
public sealed class AuthController(
    ISender sender,
    IMapper mapper,
    IAntiforgery antiforgery,
    RefreshCookieService cookies,
    ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("csrf")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CsrfTokenResponse), StatusCodes.Status200OK)]
    public IActionResult Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken!));
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Register(Register request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("login")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Login(Login request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(request, cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var session = result.Value;
        cookies.Append(Response, session.RefreshToken, session.RefreshExpiresAtUtc);
        return Ok(mapper.Map<LoginResponse>(session.AccessToken));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var rawToken = Request.Cookies[cookies.Name];
        if (string.IsNullOrEmpty(rawToken))
        {
            cookies.Delete(Response);
            return SessionUnauthorized();
        }

        var result = await sender.Send(new RefreshSession { RefreshToken = rawToken }, cancellationToken);
        if (!result.IsSuccess)
        {
            cookies.Delete(Response);
            return SessionUnauthorized();
        }

        var session = result.Value;
        cookies.Append(Response, session.RefreshToken, session.RefreshExpiresAtUtc);
        return Ok(mapper.Map<LoginResponse>(session.AccessToken));
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var rawToken = Request.Cookies[cookies.Name];
        await sender.Send(new LogoutSession { RefreshToken = rawToken }, cancellationToken);
        cookies.Delete(Response);
        return NoContent();
    }

    [HttpPost("logout-all")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."), HttpContext);
        }

        var result = await sender.Send(new LogoutAllSessions { UserId = userId.Value }, cancellationToken);
        if (!result.IsSuccess)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        cookies.Delete(Response);
        return NoContent();
    }

    [HttpPost("confirm-email")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Confirm(ConfirmEmail request, CancellationToken cancellationToken) =>
        Execute(request, false, cancellationToken);

    [HttpPost("resend-confirmation")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Resend(ResendConfirmation request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public Task<IActionResult> Forgot(ForgotPassword request, CancellationToken cancellationToken) =>
        Execute(request, true, cancellationToken);

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Reset(ResetPassword request, CancellationToken cancellationToken) =>
        Execute(request, false, cancellationToken);

    private IActionResult SessionUnauthorized()
    {
        Response.Headers["WWW-Authenticate"] = "Bearer";
        return ApiProblem.FromError(
            Error.Unauthorized("auth.unauthorized", "The session is invalid or has expired."), HttpContext);
    }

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
