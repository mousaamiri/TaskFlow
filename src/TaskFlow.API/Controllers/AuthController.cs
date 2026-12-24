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
using TaskFlow.Application.Contracts;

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
    [ProducesResponseType(typeof(TwoFactorChallengeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> Login(Login request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(request, cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        return result.Value switch
        {
            AuthenticatedLogin authenticated => IssueSession(authenticated.Session),
            TwoFactorChallengeIssued challenge => Ok(mapper.Map<TwoFactorChallengeResponse>(challenge)),
            _ => throw new InvalidOperationException("Unexpected login outcome."),
        };
    }

    [HttpPost("login/2fa")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> CompleteTwoFactorLogin(
        TwoFactorChallengeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new CompleteTwoFactorLogin
            {
                ChallengeToken = request.ChallengeToken ?? string.Empty,
                Code = request.Code ?? string.Empty,
            },
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        return IssueSession(result.Value);
    }

    [HttpPost("2fa/enroll/begin")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(typeof(TwoFactorSetupResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> BeginTwoFactorEnrollment(
        BeginTwoFactorEnrollmentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new BeginTwoFactorEnrollment
            {
                ChallengeToken = request.ChallengeToken ?? string.Empty,
                RecoveryAuthorization = request.RecoveryAuthorization,
            },
            cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<TwoFactorSetupResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    [HttpPost("2fa/enroll/confirm")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(typeof(TwoFactorEnrollmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<IActionResult> ConfirmTwoFactorEnrollment(
        TwoFactorChallengeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new ConfirmTwoFactorEnrollment
            {
                ChallengeToken = request.ChallengeToken ?? string.Empty,
                Code = request.Code ?? string.Empty,
            },
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ApiProblem.FromError(result.Error!, HttpContext);
        }

        var completed = result.Value;
        cookies.Append(Response, completed.Session.RefreshToken, completed.Session.RefreshExpiresAtUtc);
        return Ok(mapper.Map<TwoFactorEnrollmentResponse>(completed));
    }

    /// <summary>
    /// Starts optional authenticator setup for the signed-in user. Bearer-authenticated; re-authentication
    /// with the password in the body is required and no cookie is used.
    /// </summary>
    [HttpPost("2fa/setup")]
    [Authorize]
    [ProducesResponseType(typeof(TwoFactorSetupResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> BeginTwoFactorSetup(
        BeginTwoFactorSetupRequest request,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."), HttpContext);
        }

        var result = await sender.Send(
            new BeginTwoFactorSetup
            {
                UserId = userId.Value,
                Password = request.Password ?? string.Empty,
            },
            cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<TwoFactorSetupResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    /// <summary>
    /// Confirms authenticator setup and returns the one-time recovery codes. Bearer-authenticated;
    /// re-authentication with the password in the body is required and no cookie is used.
    /// </summary>
    [HttpPost("2fa/confirm")]
    [Authorize]
    [ProducesResponseType(typeof(RecoveryCodesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> ConfirmTwoFactorSetup(
        ConfirmTwoFactorSetupRequest request,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."), HttpContext);
        }

        var result = await sender.Send(
            new ConfirmTwoFactorSetup
            {
                UserId = userId.Value,
                Password = request.Password ?? string.Empty,
                Code = request.Code ?? string.Empty,
            },
            cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<RecoveryCodesResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    /// <summary>
    /// Replaces the recovery codes for the signed-in user. Bearer-authenticated; re-authentication with the
    /// password in the body is required and no cookie is used.
    /// </summary>
    [HttpPost("2fa/recovery-codes/regenerate")]
    [Authorize]
    [ProducesResponseType(typeof(RecoveryCodesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RegenerateRecoveryCodes(
        RegenerateRecoveryCodesRequest request,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."), HttpContext);
        }

        var result = await sender.Send(
            new RegenerateRecoveryCodes
            {
                UserId = userId.Value,
                Password = request.Password ?? string.Empty,
            },
            cancellationToken);
        return result.IsSuccess
            ? Ok(mapper.Map<RecoveryCodesResponse>(result.Value))
            : ApiProblem.FromError(result.Error!, HttpContext);
    }

    /// <summary>
    /// Disables two-factor authentication for a non-mandatory account. Bearer-authenticated;
    /// re-authentication with the password and code in the body is required and no cookie is used.
    /// </summary>
    [HttpPost("2fa/disable")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> DisableTwoFactor(
        DisableTwoFactorRequest request,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer";
            return ApiProblem.FromError(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."), HttpContext);
        }

        var result = await sender.Send(
            new DisableTwoFactor
            {
                UserId = userId.Value,
                Password = request.Password ?? string.Empty,
                Code = request.Code ?? string.Empty,
            },
            cancellationToken);
        return result.IsSuccess ? NoContent() : ApiProblem.FromError(result.Error!, HttpContext);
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

    private IActionResult IssueSession(SessionTokens session)
    {
        cookies.Append(Response, session.RefreshToken, session.RefreshExpiresAtUtc);
        return Ok(mapper.Map<LoginResponse>(session.AccessToken));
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
