using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Tasks.Commands.ReopenTask;

public sealed class ReopenTaskCommandHandler(
    ITaskRepository tasks,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    TimeProvider timeProvider)
    : ICommandHandler<ReopenTaskCommand>
{
    public async Task<Result> Handle(ReopenTaskCommand request, CancellationToken cancellationToken)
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
                ResourceOperation.TaskReopen,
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

        var now = timeProvider.GetUtcNow();
        try
        {
            task.Reopen(request.Reason, now);
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }

        // An open task must never stay assigned to an inactive member: reopening clears an inactive
        // assignee in the same unit of work while preserving completed history.
        if (task.AssigneeId is { } assigneeId)
        {
            var assigneeMembership = await members.FindAsync(request.ProjectId, assigneeId, cancellationToken);
            if (assigneeMembership is null || !assigneeMembership.IsActive)
            {
                task.Assign(null, now);
            }
        }

        tasks.SetExpectedRowVersion(task, expectedVersion);
        return Result.Success();
    }
}
