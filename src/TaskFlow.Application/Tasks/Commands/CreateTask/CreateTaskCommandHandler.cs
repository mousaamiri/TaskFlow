using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Commands.CreateTask;

public sealed class CreateTaskCommandHandler(
    ITaskRepository tasks,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    TimeProvider timeProvider)
    : ICommandHandler<CreateTaskCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CreateTaskCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(ProjectLocks.ForProject(request.ProjectId), cancellationToken);

        var actorMembership = await members.FindAsync(request.ProjectId, actorId, cancellationToken);
        var createDecision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForTask(
                ResourceOperation.TaskCreate,
                actorId,
                request.ProjectId,
                Guid.Empty,
                null,
                Guid.Empty,
                actorMembership),
            cancellationToken);
        if (!createDecision.IsAllowed)
        {
            return createDecision.Error!;
        }

        if (request.AssigneeId is { } assigneeId)
        {
            if (assigneeId == Guid.Empty)
            {
                return Error.Validation("task.assignee.empty", "Assignee id must not be empty.");
            }

            var assignCapability = await permissions.EvaluateCurrentActorAsync(
                PermissionCodes.TasksAssign,
                cancellationToken);
            if (!assignCapability.IsAllowed)
            {
                return assignCapability.Error!;
            }

            var assignDecision = await resourceAccess.AuthorizeAsync(
                ResourceAccessRequests.ForTask(
                    ResourceOperation.TaskAssign,
                    actorId,
                    request.ProjectId,
                    Guid.Empty,
                    assigneeId,
                    Guid.Empty,
                    actorMembership),
                cancellationToken);
            if (!assignDecision.IsAllowed)
            {
                return assignDecision.Error!;
            }

            var assigneeMembership = await members.FindAsync(request.ProjectId, assigneeId, cancellationToken);
            if (assigneeMembership is null)
            {
                return Error.Validation(
                    "task.assignee.not_member",
                    "Assignee must be a member of the same project.");
            }

            if (!assigneeMembership.IsActive)
            {
                return Error.Conflict(
                    "task.assignee.inactive",
                    "Assignee must be an active member of the project.");
            }
        }

        try
        {
            var task = TaskItem.Create(
                Guid.CreateVersion7(),
                request.ProjectId,
                request.Title,
                request.Description,
                actorId,
                request.AssigneeId,
                request.DueAtUtc,
                timeProvider.GetUtcNow());
            tasks.Add(task);
            return task.Id;
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }
    }
}
