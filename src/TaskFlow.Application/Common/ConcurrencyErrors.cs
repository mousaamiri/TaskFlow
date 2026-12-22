namespace TaskFlow.Application.Common;

/// <summary>Stable precondition-failed codes for stale row versions, one per aggregate kind.</summary>
public static class ConcurrencyErrors
{
    public static readonly Error Project =
        Error.PreconditionFailed("project.version_mismatch", "The project was modified by another request.");

    public static readonly Error Task =
        Error.PreconditionFailed("task.version_mismatch", "The task was modified by another request.");

    public static readonly Error Member =
        Error.PreconditionFailed("member.version_mismatch", "The membership was modified by another request.");
}
