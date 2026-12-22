namespace TaskFlow.Application.Authorization;

/// <summary>
/// Stable application-lock names. Every project-scoped write acquires the project lock first; no use case
/// acquires two project locks, so the lock order is always: project lock → row writes.
/// </summary>
public static class ProjectLocks
{
    public static string ForProject(Guid projectId) => $"TaskFlow:Project:{projectId:N}";
}
