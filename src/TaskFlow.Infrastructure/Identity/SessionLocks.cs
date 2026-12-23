namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Transaction-scoped SQL application-lock resource names for session operations. Every path that mutates a
/// user's sessions takes the per-user lock first and the per-family lock second, so refresh, logout, logout-all,
/// password reset and deactivation for one user serialize instead of deadlocking.
/// </summary>
internal static class SessionLocks
{
    public static string User(Guid userId) => $"TaskFlow:RefreshUser:{userId:N}";

    public static string Family(Guid sessionId) => $"TaskFlow:RefreshSession:{sessionId:N}";
}
