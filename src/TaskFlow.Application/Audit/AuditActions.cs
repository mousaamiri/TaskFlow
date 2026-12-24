namespace TaskFlow.Application.Audit;

/// <summary>Fixed security-audit vocabulary. Values are never derived from client input.</summary>
public static class AuditActions
{
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string AccountLocked = "auth.account.locked";
    public const string TwoFactorChallengeIssued = "auth.2fa.challenge_issued";
    public const string TwoFactorChallengeFailed = "auth.2fa.challenge_failed";
    public const string TwoFactorChallengeCompleted = "auth.2fa.challenge_completed";
    public const string TwoFactorEnrollmentStarted = "auth.2fa.enrollment_started";
    public const string TwoFactorEnabled = "auth.2fa.enabled";
    public const string TwoFactorDisabled = "auth.2fa.disabled";
    public const string RecoveryCodeUsed = "auth.recovery_code.used";
    public const string RecoveryCodeRejected = "auth.recovery_code.rejected";
    public const string RecoveryCodesRegenerated = "auth.recovery_codes.regenerated";
    public const string AuthenticatorEmergencyReset = "auth.authenticator.emergency_reset";
    public const string PasswordReset = "auth.password.reset";
    public const string RefreshTokenReuseDetected = "session.refresh.reuse_detected";
    public const string LogoutAll = "session.logout_all";
    public const string AccountDeactivated = "account.deactivated";
    public const string AccountReactivated = "account.reactivated";
    public const string RoleAssigned = "rbac.role.assigned";
    public const string RoleRemoved = "rbac.role.removed";
    public const string RolePermissionAdded = "rbac.role_permission.added";
    public const string RolePermissionRemoved = "rbac.role_permission.removed";
    public const string GrantCreated = "rbac.grant.created";
    public const string GrantRevoked = "rbac.grant.revoked";
    public const string SensitiveDenial = "authorization.denied";
}

public static class AuditOutcomes
{
    public const string Success = "success";
    public const string Failure = "failure";
    public const string Denied = "denied";
}

public static class AuditResourceTypes
{
    public const string User = "User";
    public const string Session = "Session";
    public const string Role = "Role";
    public const string Grant = "Grant";
}
