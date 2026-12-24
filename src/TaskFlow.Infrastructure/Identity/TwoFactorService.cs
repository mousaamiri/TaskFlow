using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Implements the second-factor flows on top of the standard Identity TOTP provider and recovery-code API.
/// Every mutating flow runs in one transaction under the per-user application lock, so challenge consumption,
/// session creation, security-stamp changes and audit records commit atomically. No custom TOTP or hashing
/// algorithm is used.
/// </summary>
internal sealed class TwoFactorService(
    TaskFlowDbContext db,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    ISessionService sessions,
    IUserClaimsProvider claimsProvider,
    IAccessStateReader accessStates,
    IAccessVersionService accessVersions,
    IDatabaseLock databaseLock,
    IDataProtectionProvider dataProtectionProvider,
    IAuditLogWriter audit,
    TimeProvider timeProvider,
    ILogger<TwoFactorService> logger) : ITwoFactorService
{
    private const int RecoveryCodeCount = 10;
    private const string RecoveryCodesLoginProvider = "[AspNetUserStore]";
    private const string RecoveryCodesTokenName = "RecoveryCodes";

    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReplayWindow = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan RecoveryAuthorizationLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan PendingKeyLifetime = TimeSpan.FromMinutes(15);

    private static readonly Error InvalidCredentials = Error.Unauthorized("auth.denied", "Invalid credentials.");
    private static readonly Error ChallengeInvalid =
        Error.Unauthorized("auth.denied", "The verification code is invalid or the challenge has expired.");
    private static readonly Error AlreadyEnabled =
        Error.Conflict("twofactor.already_enabled", "Two-factor authentication is already enabled.");
    private static readonly Error NotEnabled =
        Error.Conflict("twofactor.not_enabled", "Two-factor authentication is not enabled.");
    private static readonly Error Mandatory =
        Error.Forbidden("twofactor.mandatory", "Two-factor authentication is mandatory for this account.");
    private static readonly Error IdentityWriteFailed =
        Error.Internal("auth.identity_write_failed", "The identity provider could not persist the security change.");

    private readonly IDataProtector _pendingKeyProtector =
        dataProtectionProvider.CreateProtector("TaskFlow.TwoFactor.PendingKey.v1");

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    public async Task<Result<SessionTokens>> CompleteLoginAsync(
        string challengeToken, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var probe = await ProbeChallengeAsync(challengeToken, cancellationToken);
        if (probe is null)
        {
            return ChallengeInvalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(probe.Value.UserId), cancellationToken);

        var now = Now;
        var challenge = await db.TwoFactorChallenges
            .SingleOrDefaultAsync(item => item.TokenHash == probe.Value.Hash, cancellationToken);
        if (challenge is null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var user = await users.FindByIdAsync(challenge.UserId.ToString());
        if (user is null || !IsChallengeValid(challenge, user, TwoFactorChallenge.LoginPurpose, now))
        {
            return await FailChallengeAsync<SessionTokens>(
                transaction, challenge, challenge.UserId, AuditActions.TwoFactorChallengeFailed);
        }

        var trimmedCode = code.Trim();
        if (LooksLikeTotp(trimmedCode))
        {
            var codeHash = HashCode(trimmedCode);
            if (IsReplay(user, codeHash, now)
                || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, trimmedCode))
            {
                return await FailChallengeAsync<SessionTokens>(
                    transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
            }

            RecordAcceptedCode(user, codeHash, now);
        }
        else
        {
            var redeemed = await users.RedeemTwoFactorRecoveryCodeAsync(user, trimmedCode);
            if (!redeemed.Succeeded)
            {
                return await FailChallengeAsync<SessionTokens>(
                    transaction, challenge, user.Id, AuditActions.RecoveryCodeRejected);
            }

            // A consumed recovery code is a full security event: rotate the stamp, bump the access version,
            // revoke every prior session and invalidate every other open challenge.
            var stampRotation = await users.UpdateSecurityStampAsync(user);
            if (!stampRotation.Succeeded)
            {
                return Result<SessionTokens>.Failure([await RollbackIdentityWriteAsync(transaction)]);
            }

            await accessVersions.IncrementAsync(user.Id, cancellationToken);
            await sessions.RevokeAllForUserAsync(user.Id, "recovery_code_used", cancellationToken);
            await InvalidateChallengesAsync(user.Id, now, excludeChallengeId: challenge.Id, cancellationToken);
            audit.Add(new AuditEvent(
                user.Id, AuditActions.RecoveryCodeUsed, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        }

        challenge.Consume(now);
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorChallengeCompleted, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));

        var claims = await claimsProvider.GetApprovedClaimsAsync(user.Id, cancellationToken);
        var live = await accessStates.GetAsync(user.Id, cancellationToken);
        if (live is null || !live.IsActive || !live.IsEmailConfirmed)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var sessionResult = await sessions.CreateSessionAsync(
            user.Id,
            live.AccessVersion,
            claims.Roles,
            claims.Claims,
            twoFactorVerified: true,
            auditEvent: new AuditEvent(
                user.Id, AuditActions.LoginSucceeded, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success),
            cancellationToken);
        if (!sessionResult.IsSuccess)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Result<SessionTokens>.Failure(sessionResult.Errors.ToArray());
        }

        await transaction.CommitAsync(cancellationToken);
        return sessionResult;
    }

    public async Task<Result<TwoFactorSetupResult>> BeginEnrollmentAsync(
        string challengeToken, string? recoveryAuthorization, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var probe = await ProbeChallengeAsync(challengeToken, cancellationToken);
        if (probe is null)
        {
            return ChallengeInvalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(probe.Value.UserId), cancellationToken);

        var now = Now;
        var challenge = await db.TwoFactorChallenges
            .SingleOrDefaultAsync(item => item.TokenHash == probe.Value.Hash, cancellationToken);
        if (challenge is null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var user = await users.FindByIdAsync(challenge.UserId.ToString());
        if (user is null || !IsChallengeValid(challenge, user, TwoFactorChallenge.EnrollmentPurpose, now))
        {
            return await FailChallengeAsync<TwoFactorSetupResult>(
                transaction, challenge, challenge.UserId, AuditActions.TwoFactorChallengeFailed);
        }

        if (!await IsMandatoryAsync(user.Id, cancellationToken) || user.TwoFactorEnabled)
        {
            return await FailChallengeAsync<TwoFactorSetupResult>(
                transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
        }

        if (user.TwoFactorRecoveryAuthorizationHash is { } authorizationHash)
        {
            var authorized = !string.IsNullOrWhiteSpace(recoveryAuthorization)
                && RefreshTokenHasher.TryHash(recoveryAuthorization, out var presentedHash)
                && presentedHash.SequenceEqual(authorizationHash)
                && user.TwoFactorRecoveryAuthorizationExpiresAtUtc is { } authorizationExpiresAt
                && authorizationExpiresAt > now;
            if (!authorized)
            {
                return await FailChallengeAsync<TwoFactorSetupResult>(
                    transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
            }

            // The emergency-recovery authorization is single-use: expire it as soon as it is honoured while
            // keeping the hash non-null, so a later enrollment begin still observes an authorization requirement
            // and can no longer satisfy it. The hash and expiry are cleared when enrollment completes.
            user.TwoFactorRecoveryAuthorizationExpiresAtUtc = DateTimeOffset.MinValue;
        }

        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            // The standard Identity reset is the only supported way to generate a new authenticator key. It
            // rotates the security stamp, so the challenge snapshot is rebound to the new stamp while the
            // per-user lock is still held.
            var reset = await users.ResetAuthenticatorKeyAsync(user);
            if (!reset.Succeeded)
            {
                return Result<TwoFactorSetupResult>.Failure([await RollbackIdentityWriteAsync(transaction)]);
            }

            key = await users.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(key))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return ChallengeInvalid;
            }

            challenge.RefreshSecurityStampSnapshot(user.SecurityStamp ?? string.Empty);
        }

        user.PendingAuthenticatorKey = _pendingKeyProtector.Protect(key);
        user.PendingAuthenticatorKeyCreatedAtUtc = now;
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorEnrollmentStarted, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TwoFactorSetupResult(key, BuildAuthenticatorUri(user.Email!, key));
    }

    public async Task<Result<EnrollmentCompleted>> ConfirmEnrollmentAsync(
        string challengeToken, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var probe = await ProbeChallengeAsync(challengeToken, cancellationToken);
        if (probe is null)
        {
            return ChallengeInvalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(probe.Value.UserId), cancellationToken);

        var now = Now;
        var challenge = await db.TwoFactorChallenges
            .SingleOrDefaultAsync(item => item.TokenHash == probe.Value.Hash, cancellationToken);
        if (challenge is null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var user = await users.FindByIdAsync(challenge.UserId.ToString());
        if (user is null || !IsChallengeValid(challenge, user, TwoFactorChallenge.EnrollmentPurpose, now))
        {
            return await FailChallengeAsync<EnrollmentCompleted>(
                transaction, challenge, challenge.UserId, AuditActions.TwoFactorChallengeFailed);
        }

        if (!await IsMandatoryAsync(user.Id, cancellationToken) || user.TwoFactorEnabled)
        {
            return await FailChallengeAsync<EnrollmentCompleted>(
                transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
        }

        if (user.PendingAuthenticatorKey is null
            || user.PendingAuthenticatorKeyCreatedAtUtc is not { } pendingCreatedAt
            || now - pendingCreatedAt > PendingKeyLifetime)
        {
            return await FailChallengeAsync<EnrollmentCompleted>(
                transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
        }

        var trimmedCode = code.Trim();
        var codeHash = HashCode(trimmedCode);
        if (IsReplay(user, codeHash, now)
            || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, trimmedCode))
        {
            return await FailChallengeAsync<EnrollmentCompleted>(
                transaction, challenge, user.Id, AuditActions.TwoFactorChallengeFailed);
        }

        RecordAcceptedCode(user, codeHash, now);
        var enabling = await users.SetTwoFactorEnabledAsync(user, true);
        if (!enabling.Succeeded)
        {
            return Result<EnrollmentCompleted>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        var generated = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        if (generated is null)
        {
            return Result<EnrollmentCompleted>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        var codes = generated.ToArray();

        user.PendingAuthenticatorKey = null;
        user.PendingAuthenticatorKeyCreatedAtUtc = null;
        user.TwoFactorRecoveryAuthorizationHash = null;
        user.TwoFactorRecoveryAuthorizationExpiresAtUtc = null;
        // Persist the cleared pending fields while the tracked concurrency stamp still matches the row, before
        // the set-based access-version increment rotates it.
        await db.SaveChangesAsync(cancellationToken);

        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        await sessions.RevokeAllForUserAsync(user.Id, "two_factor_enabled", cancellationToken);
        await InvalidateChallengesAsync(user.Id, now, excludeChallengeId: challenge.Id, cancellationToken);
        challenge.Consume(now);
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorEnabled, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));

        var claims = await claimsProvider.GetApprovedClaimsAsync(user.Id, cancellationToken);
        var live = await accessStates.GetAsync(user.Id, cancellationToken);
        if (live is null || !live.IsActive || !live.IsEmailConfirmed)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var sessionResult = await sessions.CreateSessionAsync(
            user.Id,
            live.AccessVersion,
            claims.Roles,
            claims.Claims,
            twoFactorVerified: true,
            auditEvent: new AuditEvent(
                user.Id, AuditActions.LoginSucceeded, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success),
            cancellationToken);
        if (!sessionResult.IsSuccess)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return Result<EnrollmentCompleted>.Failure(sessionResult.Errors.ToArray());
        }

        await transaction.CommitAsync(cancellationToken);
        return new EnrollmentCompleted(sessionResult.Value, codes);
    }

    public async Task<Result<TwoFactorSetupResult>> BeginSetupAsync(
        Guid userId, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await VerifyPasswordAsync(user, password, cancellationToken))
        {
            return InvalidCredentials;
        }

        var verifiedStamp = user.SecurityStamp;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        await db.Entry(user).ReloadAsync(cancellationToken);
        if (!string.Equals(user.SecurityStamp, verifiedStamp, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return InvalidCredentials;
        }

        var now = Now;
        if (user.TwoFactorEnabled)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return AlreadyEnabled;
        }

        var key = TryUnprotectPendingKey(user, now);
        if (string.IsNullOrEmpty(key))
        {
            var generated = await users.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(generated))
            {
                var reset = await users.ResetAuthenticatorKeyAsync(user);
                if (!reset.Succeeded)
                {
                    return Result<TwoFactorSetupResult>.Failure([await RollbackIdentityWriteAsync(transaction)]);
                }

                generated = await users.GetAuthenticatorKeyAsync(user);
            }

            if (string.IsNullOrEmpty(generated))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return InvalidCredentials;
            }

            key = generated;
            user.PendingAuthenticatorKey = _pendingKeyProtector.Protect(key);
            user.PendingAuthenticatorKeyCreatedAtUtc = now;
        }

        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorEnrollmentStarted, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TwoFactorSetupResult(key, BuildAuthenticatorUri(user.Email!, key));
    }

    public async Task<Result<TwoFactorSetupConfirmation>> ConfirmSetupAsync(
        Guid userId, string password, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await VerifyPasswordAsync(user, password, cancellationToken))
        {
            return InvalidCredentials;
        }

        var verifiedStamp = user.SecurityStamp;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        await db.Entry(user).ReloadAsync(cancellationToken);
        if (!string.Equals(user.SecurityStamp, verifiedStamp, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return InvalidCredentials;
        }

        var now = Now;
        if (user.TwoFactorEnabled)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return AlreadyEnabled;
        }

        if (string.IsNullOrEmpty(TryUnprotectPendingKey(user, now)))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return ChallengeInvalid;
        }

        var trimmedCode = code.Trim();
        var codeHash = HashCode(trimmedCode);
        if (IsReplay(user, codeHash, now)
            || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, trimmedCode))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await audit.TryWriteIndependentAsync(
                new AuditEvent(user.Id, AuditActions.TwoFactorChallengeFailed, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Failure),
                CancellationToken.None);
            return ChallengeInvalid;
        }

        RecordAcceptedCode(user, codeHash, now);
        var enabling = await users.SetTwoFactorEnabledAsync(user, true);
        if (!enabling.Succeeded)
        {
            return Result<TwoFactorSetupConfirmation>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        var generated = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        if (generated is null)
        {
            return Result<TwoFactorSetupConfirmation>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        var codes = generated.ToArray();
        user.PendingAuthenticatorKey = null;
        user.PendingAuthenticatorKeyCreatedAtUtc = null;
        await db.SaveChangesAsync(cancellationToken);

        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        await sessions.RevokeAllForUserAsync(user.Id, "two_factor_enabled", cancellationToken);
        await InvalidateChallengesAsync(user.Id, now, excludeChallengeId: null, cancellationToken);
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorEnabled, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TwoFactorSetupConfirmation(codes);
    }

    public async Task<Result<RecoveryCodesResult>> RegenerateRecoveryCodesAsync(
        Guid userId, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await VerifyPasswordAsync(user, password, cancellationToken))
        {
            return InvalidCredentials;
        }

        var verifiedStamp = user.SecurityStamp;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        await db.Entry(user).ReloadAsync(cancellationToken);
        if (!string.Equals(user.SecurityStamp, verifiedStamp, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return InvalidCredentials;
        }

        var now = Now;
        if (!user.TwoFactorEnabled)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return NotEnabled;
        }

        var generated = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        if (generated is null)
        {
            return Result<RecoveryCodesResult>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        var codes = generated.ToArray();
        var stampResult = await users.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            return Result<RecoveryCodesResult>.Failure([await RollbackIdentityWriteAsync(transaction)]);
        }

        await InvalidateChallengesAsync(user.Id, now, excludeChallengeId: null, cancellationToken);
        audit.Add(new AuditEvent(
            user.Id, AuditActions.RecoveryCodesRegenerated, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RecoveryCodesResult(codes);
    }

    public async Task<Result> DisableAsync(
        Guid userId, string password, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !await VerifyPasswordAsync(user, password, cancellationToken))
        {
            return InvalidCredentials;
        }

        var verifiedStamp = user.SecurityStamp;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(userId), cancellationToken);
        await db.Entry(user).ReloadAsync(cancellationToken);
        if (!string.Equals(user.SecurityStamp, verifiedStamp, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return InvalidCredentials;
        }

        var now = Now;
        if (await IsMandatoryAsync(user.Id, cancellationToken))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await audit.TryWriteIndependentAsync(
                new AuditEvent(user.Id, AuditActions.SensitiveDenial, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Denied),
                CancellationToken.None);
            return Mandatory;
        }

        if (!user.TwoFactorEnabled)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return NotEnabled;
        }

        var trimmedCode = code.Trim();
        if (LooksLikeTotp(trimmedCode))
        {
            var codeHash = HashCode(trimmedCode);
            if (IsReplay(user, codeHash, now)
                || !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, trimmedCode))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await audit.TryWriteIndependentAsync(
                    new AuditEvent(user.Id, AuditActions.TwoFactorChallengeFailed, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Failure),
                    CancellationToken.None);
                return ChallengeInvalid;
            }
        }
        else if (!(await users.RedeemTwoFactorRecoveryCodeAsync(user, trimmedCode)).Succeeded)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await audit.TryWriteIndependentAsync(
                new AuditEvent(user.Id, AuditActions.RecoveryCodeRejected, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Failure),
                CancellationToken.None);
            return ChallengeInvalid;
        }

        var disabling = await users.SetTwoFactorEnabledAsync(user, false);
        if (!disabling.Succeeded)
        {
            return Result.Failure(await RollbackIdentityWriteAsync(transaction));
        }

        var reset = await users.ResetAuthenticatorKeyAsync(user);
        if (!reset.Succeeded)
        {
            return Result.Failure(await RollbackIdentityWriteAsync(transaction));
        }

        var removal = await users.RemoveAuthenticationTokenAsync(
            user, RecoveryCodesLoginProvider, RecoveryCodesTokenName);
        if (!removal.Succeeded)
        {
            return Result.Failure(await RollbackIdentityWriteAsync(transaction));
        }

        user.PendingAuthenticatorKey = null;
        user.PendingAuthenticatorKeyCreatedAtUtc = null;
        user.TwoFactorRecoveryAuthorizationHash = null;
        user.TwoFactorRecoveryAuthorizationExpiresAtUtc = null;
        await db.SaveChangesAsync(cancellationToken);

        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        await sessions.RevokeAllForUserAsync(user.Id, "two_factor_disabled", cancellationToken);
        await InvalidateChallengesAsync(user.Id, now, excludeChallengeId: null, cancellationToken);
        audit.Add(new AuditEvent(
            user.Id, AuditActions.TwoFactorDisabled, AuditResourceTypes.User, user.Id.ToString(), AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success();
    }

    private async Task<(Guid UserId, byte[] Hash)?> ProbeChallengeAsync(
        string challengeToken, CancellationToken cancellationToken)
    {
        if (!RefreshTokenHasher.TryHash(challengeToken, out var hash))
        {
            return null;
        }

        var userId = await db.TwoFactorChallenges.AsNoTracking()
            .Where(challenge => challenge.TokenHash == hash)
            .Select(challenge => (Guid?)challenge.UserId)
            .SingleOrDefaultAsync(cancellationToken);
        return userId is { } id ? (id, hash) : null;
    }

    /// <summary>
    /// Verifies the re-authentication password before the caller opens its write transaction. The Identity
    /// failed-attempt and lockout writes produced by <c>CheckPasswordSignInAsync</c> must survive the rollback of
    /// the main operation, so the counter cannot be erased by repeatedly failing the privileged operation. The
    /// short transaction is serialized under the per-user application lock and reloads the tracked user first, so
    /// concurrent failed attempts increment the counter instead of losing updates through a stale
    /// <c>ConcurrencyStamp</c>.
    /// </summary>
    private async Task<bool> VerifyPasswordAsync(
        ApplicationUser user,
        string password,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(SessionLocks.User(user.Id), cancellationToken);
        await db.Entry(user).ReloadAsync(cancellationToken);

        var signInResult = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);

        // Commit even when the password is wrong: the failed-attempt and lockout writes must persist independently
        // of the caller's later main-operation transaction.
        await transaction.CommitAsync(CancellationToken.None);

        if (signInResult.Succeeded)
        {
            return true;
        }

        await audit.TryWriteIndependentAsync(
            new AuditEvent(
                user.Id,
                signInResult.IsLockedOut ? AuditActions.AccountLocked : AuditActions.LoginFailed,
                AuditResourceTypes.User,
                user.Id.ToString(),
                AuditOutcomes.Failure),
            CancellationToken.None);
        return false;
    }

    private static async Task<Error> RollbackIdentityWriteAsync(IDbContextTransaction transaction)
    {
        await transaction.RollbackAsync(CancellationToken.None);
        return IdentityWriteFailed;
    }

    private async Task<Result<T>> FailChallengeAsync<T>(
        IDbContextTransaction transaction,
        TwoFactorChallenge? challenge,
        Guid userId,
        string auditAction)
    {
        if (challenge is not null && !challenge.IsConsumed)
        {
            if (challenge.Attempts < challenge.MaxAttempts)
            {
                challenge.RegisterFailedAttempt();
            }

            // The attempt limit is terminal: the final failure consumes the challenge so it can never be retried
            // and no attempt is recorded past the limit.
            if (challenge.Attempts >= challenge.MaxAttempts)
            {
                challenge.Consume(Now);
            }

            await db.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
        }
        else
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await audit.TryWriteIndependentAsync(
            new AuditEvent(userId, auditAction, AuditResourceTypes.User, userId.ToString(), AuditOutcomes.Failure),
            CancellationToken.None);
        logger.LogWarning(
            "Two-factor challenge rejected. UserId={UserId} Action={Action}", userId, auditAction);
        return Result<T>.Failure([ChallengeInvalid]);
    }

    private string? TryUnprotectPendingKey(ApplicationUser user, DateTimeOffset now)
    {
        if (user.PendingAuthenticatorKey is null
            || user.PendingAuthenticatorKeyCreatedAtUtc is not { } pendingCreatedAt
            || now - pendingCreatedAt > PendingKeyLifetime)
        {
            return null;
        }

        try
        {
            return _pendingKeyProtector.Unprotect(user.PendingAuthenticatorKey);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private Task InvalidateChallengesAsync(
        Guid userId, DateTimeOffset now, Guid? excludeChallengeId, CancellationToken cancellationToken)
    {
        var query = db.TwoFactorChallenges
            .Where(challenge => challenge.UserId == userId && challenge.ConsumedAtUtc == null);
        if (excludeChallengeId is { } excluded)
        {
            query = query.Where(challenge => challenge.Id != excluded);
        }

        return query.ExecuteUpdateAsync(
            setters => setters
                .SetProperty(challenge => challenge.ConsumedAtUtc, now)
                .SetProperty(challenge => challenge.ConcurrencyStamp, Guid.NewGuid()),
            cancellationToken);
    }

    private async Task<bool> IsMandatoryAsync(Guid userId, CancellationToken cancellationToken)
    {
        var privileged = new[]
        {
            RbacCatalog.SuperAdmin.ToUpperInvariant(),
            RbacCatalog.Admin.ToUpperInvariant(),
        };
        return await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == userId
                && role.NormalizedName != null
                && privileged.Contains(role.NormalizedName)
            select role.Id).AnyAsync(cancellationToken);
    }

    private static bool IsChallengeValid(
        TwoFactorChallenge challenge, ApplicationUser user, string expectedPurpose, DateTimeOffset now) =>
        challenge.Purpose == expectedPurpose
        && !challenge.IsConsumed
        && !challenge.IsExpiredAt(now)
        && challenge.Attempts < challenge.MaxAttempts
        && user.IsActive
        && user.EmailConfirmed
        && user.AccessVersion == challenge.AccessVersionSnapshot
        && (user.SecurityStamp ?? string.Empty) == challenge.SecurityStampSnapshot;

    private static bool LooksLikeTotp(string trimmedCode) =>
        trimmedCode.Length == 6 && trimmedCode.All(character => character is >= '0' and <= '9');

    private static byte[] HashCode(string trimmedCode) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(trimmedCode));

    private static bool IsReplay(ApplicationUser user, byte[] codeHash, DateTimeOffset now)
    {
        if (user.LastAcceptedTwoFactorCodeHashes is { Length: > 0 } ring
            && ring.Split(',').Contains(Convert.ToHexString(codeHash), StringComparer.Ordinal))
        {
            return true;
        }

        // Rows written before the digest ring existed only carry the single-digest columns, so the legacy
        // check is retained and still honours its replay window.
        return user.LastAcceptedTwoFactorCodeHash is { } previous
            && previous.SequenceEqual(codeHash)
            && user.LastAcceptedTwoFactorCodeAtUtc is { } acceptedAt
            && now - acceptedAt < ReplayWindow;
    }

    private static void RecordAcceptedCode(ApplicationUser user, byte[] codeHash, DateTimeOffset now)
    {
        var digest = Convert.ToHexString(codeHash);
        var entries = string.IsNullOrEmpty(user.LastAcceptedTwoFactorCodeHashes)
            ? new List<string>()
            : [.. user.LastAcceptedTwoFactorCodeHashes.Split(',')];
        entries.RemoveAll(entry => entry == digest);
        entries.Insert(0, digest);
        if (entries.Count > ApplicationUser.ReplayRingSize)
        {
            entries.RemoveRange(ApplicationUser.ReplayRingSize, entries.Count - ApplicationUser.ReplayRingSize);
        }

        user.LastAcceptedTwoFactorCodeHashes = string.Join(',', entries);
        user.LastAcceptedTwoFactorCodeHash = codeHash;
        user.LastAcceptedTwoFactorCodeAtUtc = now;
    }

    private static string BuildAuthenticatorUri(string email, string key) =>
        $"otpauth://totp/TaskFlow:{Uri.EscapeDataString(email)}?secret={key}&issuer=TaskFlow&digits=6&period=30";
}
