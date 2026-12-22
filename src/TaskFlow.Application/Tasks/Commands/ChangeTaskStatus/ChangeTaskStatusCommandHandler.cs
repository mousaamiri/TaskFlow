using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tasks.Commands.ChangeTaskStatus;

public sealed class ChangeTaskStatusCommandHandler(
    ITaskRepository tasks,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    TimeProvider timeProvider)
    : ICommandHandler<ChangeTaskStatusCommand>
{
    public async Task<Result> Handle(ChangeTaskStatusCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        if (!IfMatchPreconditions.TryGet(
                request.ExpectedRowVersion,
                "task.if_match.required",
                out var expectedVersion,
                out var versionError))
        {
            return versionError;
        }

        if (!EnumParsing.TryParseDefined<TaskItemStatus>(request.Status, out var targetStatus))
        {
            return Error.Validation("task.status.invalid", "Task status is invalid.");
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(ProjectLocks.ForProject(request.ProjectId), cancellationToken);

        var task = await tasks.FindAsync(request.ProjectId, request.TaskId, cancellationToken);
        if (task is null)
        {
            return Error.NotFound("task.not_found", "Task was not found.");
        }

        var actorMembership = await members.FindAsync(request.ProjectId, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForTask(
                ResourceOperation.TaskStatusChange,
                actorId,
                request.ProjectId,
                request.TaskId,
                task.AssigneeId,
                task.CreatedBy,
                actorMembership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        try
        {
            task.ChangeStatus(targetStatus, timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }

        tasks.SetExpectedRowVersion(task, expectedVersion);
        return Result.Success();
    }
}
