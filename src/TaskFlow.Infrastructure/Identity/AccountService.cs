using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Identity;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

internal sealed class AccountService(TaskFlowDbContext db, UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn, IAccountMail mail, ISessionService sessions,
    IUserClaimsProvider claimsProvider, IAccessStateReader accessStates,
    IAccessVersionService accessVersions, IDatabaseLock databaseLock,
    IAuditLogWriter audit, TimeProvider timeProvider) : IAccountService
{
    private const int LoginSnapshotAttempts = 3;
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);

    // A failed login for an address that matches no account carries no user id, so the audit resource id is a
    // fixed, non-personal marker rather than the submitted email.
    private const string UnmatchedAccountResourceId = "unmatched";

    private static Error Invalid => Error.Validation("auth.invalid", "Invalid account request or expired token.");

    private static Error LoginDenied => Error.Unauthorized("auth.denied", "Invalid credentials.");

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
                    await transaction.RollbackAsync(CancellationToken.None);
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
                await transaction.RollbackAsync(CancellationToken.None);
                return Result.Success();
            }
        }
        await SendAsync(user, false, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<LoginOutcome>> LoginAsync(Login request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            await audit.TryWriteIndependentAsync(
                FailedLoginEvent(null, UnmatchedAccountResourceId),
                CancellationToken.None);
            return LoginDenied;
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
                await audit.TryWriteIndependentAsync(
                    FailedLoginEvent(user.Id, user.Id.ToString()),
                    CancellationToken.None);
                return LoginDenied;
            }

            var versionAtReload = user.AccessVersion;
            var signInResult = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
            if (signInResult.IsLockedOut)
            {
                await audit.TryWriteIndependentAsync(
                    new AuditEvent(user.Id, AuditActions.AccountLocked, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Failure),
                    CancellationToken.None);
                return LoginDenied;
            }
            if (!signInResult.Succeeded)
            {
                await audit.TryWriteIndependentAsync(
                    new AuditEvent(user.Id, AuditActions.LoginFailed, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Failure),
                    CancellationToken.None);
                return LoginDenied;
            }

            var claims = await claimsProvider.GetApprovedClaimsAsync(user.Id, cancellationToken);
            var stateAfter = await accessStates.GetAsync(user.Id, cancellationToken);
            if (stateAfter is not { IsActive: true, IsEmailConfirmed: true }
                || stateAfter.AccessVersion != versionAtReload)
            {
                continue;
            }

            if (user.TwoFactorEnabled)
            {
                var (rawToken, expiresAtUtc) = await IssueChallengeAsync(
                    user, versionAtReload, TwoFactorChallenge.LoginPurpose, cancellationToken);
                return new TwoFactorChallengeIssued(rawToken, expiresAtUtc, EnrollmentRequired: false);
            }

            if (TwoFactorPolicy.IsMandatory(claims.Roles))
            {
                var (rawToken, expiresAtUtc) = await IssueChallengeAsync(
                    user, versionAtReload, TwoFactorChallenge.EnrollmentPurpose, cancellationToken);
                return new TwoFactorChallengeIssued(rawToken, expiresAtUtc, EnrollmentRequired: true);
            }

            var sessionResult = await sessions.CreateSessionAsync(
                user.Id,
                versionAtReload,
                claims.Roles,
                claims.Claims,
                twoFactorVerified: false,
                auditEvent: new AuditEvent(
                    user.Id, AuditActions.LoginSucceeded, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success),
                cancellationToken);
            return sessionResult.IsSuccess
                ? Result<LoginOutcome>.Success(new AuthenticatedLogin(sessionResult.Value))
                : Result<LoginOutcome>.Failure(sessionResult.Errors.ToArray());
        }

        return LoginDenied;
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
            await transaction.RollbackAsync(CancellationToken.None);
            return Invalid;
        }

        // A password reset is a security event: prior access tokens must stop working immediately.
        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        await sessions.RevokeAllForUserAsync(user.Id, "password_reset", cancellationToken);
        await InvalidateChallengesAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
        audit.Add(new AuditEvent(
            ActorId: null, AuditActions.PasswordReset, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<(string RawToken, DateTimeOffset ExpiresAtUtc)> IssueChallengeAsync(
        ApplicationUser user,
        long accessVersion,
        string purpose,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var rawToken = RefreshTokenHasher.CreateRawToken();
        if (!RefreshTokenHasher.TryHash(rawToken, out var hash))
        {
            throw new InvalidOperationException("Failed to hash a freshly generated challenge token.");
        }

        var expiresAtUtc = now.Add(ChallengeLifetime);
        var challenge = TwoFactorChallenge.Create(
            Guid.NewGuid(),
            user.Id,
            purpose,
            hash,
            now,
            expiresAtUtc,
            TwoFactorChallenge.DefaultMaxAttempts,
            accessVersion,
            user.SecurityStamp ?? string.Empty);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(user.Id), cancellationToken);

        // A new challenge invalidates any previous open challenge for the same user and purpose so the
        // challenge store cannot accumulate live tokens.
        await db.TwoFactorChallenges
            .Where(existing => existing.UserId == user.Id
                && existing.Purpose == purpose
                && existing.ConsumedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(existing => existing.ConsumedAtUtc, now)
                    .SetProperty(existing => existing.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);

        db.TwoFactorChallenges.Add(challenge);
        // The issue record belongs to the same unit of work as the challenge it describes, so a failed audit write
        // cannot leave an unaudited live challenge behind.
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorChallengeIssued, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (rawToken, expiresAtUtc);
    }

    private static AuditEvent FailedLoginEvent(Guid? actorId, string resourceId) =>
        new(actorId, AuditActions.LoginFailed, AuditResourceTypes.User, resourceId, AuditOutcomes.Failure);

    private Task InvalidateChallengesAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.TwoFactorChallenges
            .Where(challenge => challenge.UserId == userId && challenge.ConsumedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(challenge => challenge.ConsumedAtUtc, now)
                    .SetProperty(challenge => challenge.ConcurrencyStamp, Guid.NewGuid()),
                cancellationToken);
}
