using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;

namespace TaskFlow.Application.Tasks.Commands.UpdateTask;

public sealed class UpdateTaskCommandHandler(
    ITaskRepository tasks,
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    TimeProvider timeProvider)
    : ICommandHandler<UpdateTaskCommand>
{
    public async Task<Result> Handle(UpdateTaskCommand request, CancellationToken cancellationToken)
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
                ResourceOperation.TaskUpdate,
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
            task.UpdateDetails(request.Title, request.Description, request.DueAtUtc, timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }

        tasks.SetExpectedRowVersion(task, expectedVersion);
        return Result.Success();
    }
}
