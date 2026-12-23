using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Identity;

internal sealed class AccountService(TaskFlowDbContext db, UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn, IAccountMail mail, ISessionService sessions,
    IUserClaimsProvider claimsProvider, IAccessStateReader accessStates,
    IAccessVersionService accessVersions, IDatabaseLock databaseLock) : IAccountService
{
    private const int LoginSnapshotAttempts = 3;

    private static Error Invalid => Error.Validation("auth.invalid", "Invalid account request or expired token.");

    public async Task<Result> RegisterAsync(Register request, CancellationToken cancellationToken)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = request.Email, UserName = request.Email };
        foreach (var validator in users.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(users, user, request.Password)).Succeeded)
            {
                return Invalid;
            }
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            try
            {
                var result = await users.CreateAsync(user, request.Password);
                if (!result.Succeeded)
                {
                    return result.Errors.All(e => e.Code is "DuplicateEmail" or "DuplicateUserName")
                        ? Result.Success() : Result.Failure(Invalid);
                }
                db.Add(UserProfile.Create(user.Id, request.DisplayName, request.Department));
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 }
                && ex.Entries.Any(entry => entry.Entity is ApplicationUser))
            {
                return Result.Success();
            }
        }
        await SendAsync(user, false, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<SessionTokens>> LoginAsync(Login request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return Error.Unauthorized("auth.denied", "Invalid credentials.");
        }

        // The password hash, account status, access version, and role/claim snapshot must come from one
        // consistent state. Each attempt reloads the tracked user so the password hash and the access version
        // are read from the same row, verifies the password against that same hash, and only issues a token
        // when the version is unchanged after the claim load; otherwise it retries from scratch.
        for (var attempt = 0; attempt < LoginSnapshotAttempts; attempt++)
        {
            await db.Entry(user).ReloadAsync(cancellationToken);
            if (user is not { IsActive: true, EmailConfirmed: true })
            {
                break;
            }

            var versionAtReload = user.AccessVersion;
            if (!(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
            {
                return Error.Unauthorized("auth.denied", "Invalid credentials.");
            }

            var claims = await claimsProvider.GetApprovedClaimsAsync(user.Id, cancellationToken);
            var stateAfter = await accessStates.GetAsync(user.Id, cancellationToken);
            if (stateAfter is { IsActive: true, IsEmailConfirmed: true }
                && stateAfter.AccessVersion == versionAtReload)
            {
                return await sessions.CreateSessionAsync(
                    user.Id, versionAtReload, claims.Roles, claims.Claims, cancellationToken);
            }
        }

        return Error.Unauthorized("auth.denied", "Invalid credentials.");
    }

    public async Task<Result> ConfirmAsync(ConfirmEmail request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(request.Email);
        if (user is { IsActive: true, EmailConfirmed: false } &&
            (await users.ConfirmEmailAsync(user, request.Token)).Succeeded)
        {
            return Result.Success();
        }
        return Invalid;
    }

    public Task<Result> ResendAsync(ResendConfirmation request, CancellationToken cancellationToken) =>
        RequestMailAsync(request.Email, false, cancellationToken);

    public Task<Result> ForgotAsync(ForgotPassword request, CancellationToken cancellationToken) =>
        RequestMailAsync(request.Email, true, cancellationToken);

    private async Task<Result> RequestMailAsync(string email, bool reset, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is { IsActive: true } && user.EmailConfirmed == reset)
        {
            await SendAsync(user, reset, cancellationToken);
        }
        return Result.Success();
    }

    private async Task SendAsync(ApplicationUser user, bool reset, CancellationToken cancellationToken)
    {
        var token = reset ? await users.GeneratePasswordResetTokenAsync(user)
            : await users.GenerateEmailConfirmationTokenAsync(user);
        await mail.SendAsync(user.Email!, reset, token, cancellationToken);
    }

    public async Task<Result> ResetAsync(ResetPassword request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(request.Email);
        if (user is not { IsActive: true, EmailConfirmed: true })
        {
            return Invalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(user.Id), cancellationToken);
        if (!(await users.ResetPasswordAsync(user, request.Token, request.NewPassword)).Succeeded)
        {
            return Invalid;
        }

        // A password reset is a security event: prior access tokens must stop working immediately.
        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        await sessions.RevokeAllForUserAsync(user.Id, "password_reset", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }
}
