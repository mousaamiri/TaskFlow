using TaskFlow.Application.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Authorization;

/// <summary>
/// The single testable access matrix: local responsibility × operation × relationship. Global RBAC
/// capabilities are checked before this matrix and are never widened by an unrelated role. The local
/// responsibility is a hard ceiling: a local Viewer can never write even with a grant or a higher global
/// role, and an Employee can only read/transition tasks assigned to them.
/// </summary>
public static class ResourceAccessRules
{
    public static ResourceAccessDecision Decide(ResourceAccessRequest request)
    {
        if (request.ActorId == Guid.Empty)
        {
            return ResourceAccessDecision.Denied(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."));
        }

        if (request.ProjectId == Guid.Empty)
        {
            return ResourceAccessDecision.Denied(NotFoundFor(request.Kind));
        }

        if (!request.IsActiveMember
            || request.LocalResponsibility is not { } responsibility
            || !Enum.IsDefined(responsibility))
        {
            // A non-member or inactive member is outside the actor's view; hide the resource uniformly.
            return ResourceAccessDecision.Denied(NotFoundFor(request.Kind));
        }

        return request.Kind switch
        {
            ResourceKind.Project => DecideProject(request.Operation, responsibility),
            ResourceKind.Task => DecideTask(
                request.Operation,
                responsibility,
                request.ActorId,
                request.TaskAssigneeId),
            _ => ResourceAccessDecision.Denied(Forbidden()),
        };
    }

    /// <summary>True when the local responsibility is allowed to perform <paramref name="operation"/> in principle.</summary>
    public static bool IsOperationAllowed(ResourceOperation operation, ProjectResponsibility responsibility) =>
        operation switch
        {
            ResourceOperation.ProjectRead => true,
            ResourceOperation.ProjectUpdate => responsibility == ProjectResponsibility.ProjectManager,
            ResourceOperation.ProjectDelete => responsibility == ProjectResponsibility.ProjectManager,
            ResourceOperation.MemberList => responsibility == ProjectResponsibility.ProjectManager,
            ResourceOperation.MemberManage => responsibility == ProjectResponsibility.ProjectManager,
            ResourceOperation.TaskRead => true,
            ResourceOperation.TaskCreate => responsibility is ProjectResponsibility.ProjectManager or ProjectResponsibility.TeamLeader,
            ResourceOperation.TaskUpdate => responsibility is ProjectResponsibility.ProjectManager or ProjectResponsibility.TeamLeader,
            ResourceOperation.TaskStatusChange => responsibility is ProjectResponsibility.ProjectManager
                or ProjectResponsibility.TeamLeader
                or ProjectResponsibility.Employee,
            ResourceOperation.TaskAssign => responsibility is ProjectResponsibility.ProjectManager or ProjectResponsibility.TeamLeader,
            ResourceOperation.TaskReopen => responsibility is ProjectResponsibility.ProjectManager or ProjectResponsibility.TeamLeader,
            _ => false,
        };

    private static ResourceAccessDecision DecideProject(
        ResourceOperation operation,
        ProjectResponsibility responsibility)
    {
        if (operation is not (
                ResourceOperation.ProjectRead
                or ResourceOperation.ProjectUpdate
                or ResourceOperation.ProjectDelete
                or ResourceOperation.MemberList
                or ResourceOperation.MemberManage))
        {
            return ResourceAccessDecision.Denied(Forbidden());
        }

        return IsOperationAllowed(operation, responsibility)
            ? ResourceAccessDecision.Allowed()
            : ResourceAccessDecision.Denied(Forbidden());
    }

    private static ResourceAccessDecision DecideTask(
        ResourceOperation operation,
        ProjectResponsibility responsibility,
        Guid actorId,
        Guid? assigneeId)
    {
        if (operation is not (
                ResourceOperation.TaskRead
                or ResourceOperation.TaskCreate
                or ResourceOperation.TaskUpdate
                or ResourceOperation.TaskStatusChange
                or ResourceOperation.TaskAssign
                or ResourceOperation.TaskReopen))
        {
            return ResourceAccessDecision.Denied(Forbidden());
        }

        if (!IsOperationAllowed(operation, responsibility))
        {
            return ResourceAccessDecision.Denied(Forbidden());
        }

        // Employee scope is defined by AssigneeId, never by CreatedBy. A task without an assignee is
        // outside an Employee's read view; writes on an existing task are forbidden by relationship.
        if (responsibility == ProjectResponsibility.Employee)
        {
            var assignedToActor = assigneeId == actorId;
            if (operation == ResourceOperation.TaskRead)
            {
                return assignedToActor
                    ? ResourceAccessDecision.Allowed()
                    : ResourceAccessDecision.Denied(NotFoundFor(ResourceKind.Task));
            }

            return assignedToActor
                ? ResourceAccessDecision.Allowed()
                : ResourceAccessDecision.Denied(Forbidden());
        }

        return ResourceAccessDecision.Allowed();
    }

    private static Error NotFoundFor(ResourceKind kind) => kind == ResourceKind.Task
        ? Error.NotFound("task.not_found", "Task was not found.")
        : Error.NotFound("project.not_found", "Project was not found.");

    private static Error Forbidden() =>
        Error.Forbidden("resource.forbidden", "You are not allowed to perform this operation on this resource.");
}
