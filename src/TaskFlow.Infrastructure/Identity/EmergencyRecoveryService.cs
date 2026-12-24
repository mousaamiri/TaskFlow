using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Rbac;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// CLI-only emergency reset of a privileged account's second factors. It requires explicit operator
/// confirmation, runs in a single transaction and issues a single-use enrollment authorization whose raw
/// value is returned once to the caller and never stored or logged.
/// </summary>
internal sealed class EmergencyRecoveryService(
    TaskFlowDbContext db,
    UserManager<ApplicationUser> users,
    ISessionService sessions,
    IAccessVersionService accessVersions,
    IDatabaseLock databaseLock,
    IAuditLogWriter audit,
    TimeProvider timeProvider,
    ILogger<EmergencyRecoveryService> logger) : IEmergencyRecoveryService
{
    private const string SuperAdminLock = "TaskFlow:SuperAdmin";
    private const string RecoveryReason = "emergency_recovery";
    private const string IdentityTokenProvider = "[AspNetUserStore]";
    private const string AuthenticatorKeyName = "AuthenticatorKey";
    private const string RecoveryCodesName = "RecoveryCodes";
    private const int MaxReasonLength = 200;

    private static readonly TimeSpan RecoveryAuthorizationLifetime = TimeSpan.FromMinutes(30);

    private static string OperatorIdentity => $"{Environment.UserName}@{Environment.MachineName}";

    public async Task<EmergencyRecoveryOutcome> ExecuteAsync(
        string? email,
        string? reason,
        Func<string, bool> confirm,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirm);

        if (string.IsNullOrWhiteSpace(email))
        {
            return Failure("emergency.email.required", "An account email is required.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Failure("emergency.reason.required", "A reason is required.");
        }

        if (reason.Trim().Length > MaxReasonLength)
        {
            return Failure("emergency.reason.invalid", $"The reason must be at most {MaxReasonLength} characters.");
        }

        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            return Failure("emergency.user_not_found", "No account exists for that email.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await RbacSqlLocks.AcquireAsync(db, SuperAdminLock, cancellationToken);
            await databaseLock.AcquireAsync(SessionLocks.User(user.Id), cancellationToken);
            await db.Entry(user).ReloadAsync(cancellationToken);

            if (!await IsEligibleTargetAsync(user, cancellationToken))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await WriteIndependentFailureAsync(user.Id, cancellationToken);
                logger.LogWarning(
                    "Emergency 2FA reset refused: ineligible target. Operator={Operator} TargetUserId={TargetUserId}",
                    OperatorIdentity,
                    user.Id);
                return Failure(
                    "emergency.ineligible_target",
                    "The target account is not eligible for emergency recovery.");
            }

            if (!confirm($"Emergency 2FA reset for {user.Email}. Type YES to continue:"))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await WriteIndependentFailureAsync(user.Id, cancellationToken);
                logger.LogWarning(
                    "Emergency 2FA reset cancelled by operator. Operator={Operator} TargetUserId={TargetUserId}",
                    OperatorIdentity,
                    user.Id);
                return Failure("emergency.cancelled", "The emergency recovery was cancelled.");
            }

            var now = timeProvider.GetUtcNow();
            var rawAuthorization = RefreshTokenHasher.CreateRawToken();
            if (!RefreshTokenHasher.TryHash(rawAuthorization, out var authorizationHash))
            {
                throw new InvalidOperationException("Failed to hash a freshly generated recovery authorization.");
            }

            user.TwoFactorEnabled = false;
            var reset = await users.ResetAuthenticatorKeyAsync(user);
            if (!reset.Succeeded)
            {
                return await EmergencyWriteFailureAsync(transaction);
            }

            var keyRemoval = await users.RemoveAuthenticationTokenAsync(
                user, IdentityTokenProvider, AuthenticatorKeyName);
            if (!keyRemoval.Succeeded)
            {
                return await EmergencyWriteFailureAsync(transaction);
            }

            var codeRemoval = await users.RemoveAuthenticationTokenAsync(
                user, IdentityTokenProvider, RecoveryCodesName);
            if (!codeRemoval.Succeeded)
            {
                return await EmergencyWriteFailureAsync(transaction);
            }

            user.PendingAuthenticatorKey = null;
            user.PendingAuthenticatorKeyCreatedAtUtc = null;
            user.LastAcceptedTwoFactorCodeHash = null;
            user.LastAcceptedTwoFactorCodeAtUtc = null;
            user.LastAcceptedTwoFactorCodeHashes = null;
            user.TwoFactorRecoveryAuthorizationHash = authorizationHash;
            user.TwoFactorRecoveryAuthorizationExpiresAtUtc = now.Add(RecoveryAuthorizationLifetime);
            var stampRotation = await users.UpdateSecurityStampAsync(user);
            if (!stampRotation.Succeeded)
            {
                return await EmergencyWriteFailureAsync(transaction);
            }

            await accessVersions.IncrementAsync(user.Id, cancellationToken);
            await sessions.RevokeAllForUserAsync(user.Id, RecoveryReason, cancellationToken);
            await db.TwoFactorChallenges
                .Where(challenge => challenge.UserId == user.Id && challenge.ConsumedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(challenge => challenge.ConsumedAtUtc, now)
                        .SetProperty(challenge => challenge.ConcurrencyStamp, Guid.NewGuid()),
                    cancellationToken);

            audit.Add(new AuditEvent(
                null,
                AuditActions.AuthenticatorEmergencyReset,
                AuditResourceTypes.User,
                user.Id.ToString(),
                AuditOutcomes.Success));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Emergency 2FA reset completed. Operator={Operator} TargetUserId={TargetUserId}",
                OperatorIdentity,
                user.Id);
            return new EmergencyRecoveryOutcome(true, rawAuthorization, null, null);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<bool> IsEligibleTargetAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        // A privileged account that already went through an emergency reset has 2FA disabled and a pending
        // recovery authorization. If enrollment was interrupted (for example the provisioning response was lost
        // or the pending key expired) the operator must be able to re-run the CLI to issue a fresh authorization;
        // otherwise the account would be permanently stranded. A privileged account that never had a factor
        // (no recovery authorization) stays ineligible, as before.
        if (!user.IsActive
            || !user.EmailConfirmed
            || (!user.TwoFactorEnabled && user.TwoFactorRecoveryAuthorizationHash is null))
        {
            return false;
        }

        var privilegedRoleNames = RbacCatalog.Roles
            .Where(role => role.IsPrivileged)
            .Select(role => role.Name.ToUpperInvariant())
            .ToArray();
        return await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == user.Id
                && role.NormalizedName != null
                && privilegedRoleNames.Contains(role.NormalizedName)
            select userRole.UserId
        ).AnyAsync(cancellationToken);
    }

    private Task WriteIndependentFailureAsync(Guid userId, CancellationToken cancellationToken) =>
        audit.TryWriteIndependentAsync(
            new AuditEvent(
                null,
                AuditActions.AuthenticatorEmergencyReset,
                AuditResourceTypes.User,
                userId.ToString(),
                AuditOutcomes.Failure),
            cancellationToken);

    private static async Task<EmergencyRecoveryOutcome> EmergencyWriteFailureAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        await transaction.RollbackAsync(CancellationToken.None);
        return Failure(
            "emergency.identity_write_failed",
            "The identity provider could not persist the emergency recovery change.");
    }

    private static EmergencyRecoveryOutcome Failure(string code, string message) =>
        new(false, null, code, message);
}
