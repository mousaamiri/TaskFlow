using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Authorization;

/// <summary>Builds record-level requests from server-loaded membership and task facts.</summary>
internal static class ResourceAccessRequests
{
    internal static ResourceAccessRequest ForProject(
        ResourceOperation operation,
        Guid actorId,
        Guid projectId,
        ProjectMembershipInfo? membership) =>
        new(
            ResourceKind.Project,
            operation,
            actorId,
            projectId,
            membership?.Responsibility,
            membership?.IsActive ?? false);

    internal static ResourceAccessRequest ForProject(
        ResourceOperation operation,
        Guid actorId,
        Guid projectId,
        ProjectMember? membership) =>
        new(
            ResourceKind.Project,
            operation,
            actorId,
            projectId,
            membership?.Responsibility,
            membership?.IsActive ?? false);

    internal static ResourceAccessRequest ForTask(
        ResourceOperation operation,
        Guid actorId,
        Guid projectId,
        Guid taskId,
        Guid? assigneeId,
        Guid createdBy,
        ProjectMembershipInfo? membership) =>
        new(
            ResourceKind.Task,
            operation,
            actorId,
            projectId,
            membership?.Responsibility,
            membership?.IsActive ?? false,
            taskId,
            assigneeId,
            createdBy);

    internal static ResourceAccessRequest ForTask(
        ResourceOperation operation,
        Guid actorId,
        Guid projectId,
        Guid taskId,
        Guid? assigneeId,
        Guid createdBy,
        ProjectMember? membership) =>
        new(
            ResourceKind.Task,
            operation,
            actorId,
            projectId,
            membership?.Responsibility,
            membership?.IsActive ?? false,
            taskId,
            assigneeId,
            createdBy);
}
