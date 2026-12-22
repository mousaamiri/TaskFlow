using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Tasks.Commands.AssignTask;

public sealed class AssignTaskCommandHandler(
    ITaskRepository tasks,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    TimeProvider timeProvider)
    : ICommandHandler<AssignTaskCommand>
{
    public async Task<Result> Handle(AssignTaskCommand request, CancellationToken cancellationToken)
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

        if (request.AssigneeId == Guid.Empty)
        {
            return Error.Validation("task.assignee.empty", "Assignee id must not be empty.");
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
                ResourceOperation.TaskAssign,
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

        if (request.AssigneeId is { } assigneeId)
        {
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
            task.Assign(request.AssigneeId, timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }

        tasks.SetExpectedRowVersion(task, expectedVersion);
        return Result.Success();
    }
}
