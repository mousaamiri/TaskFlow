using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Projects.Members.Commands.ChangeProjectMemberRole;

public sealed class ChangeProjectMemberRoleCommandHandler(
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    IAccessVersionService accessVersions)
    : ICommandHandler<ChangeProjectMemberRoleCommand>
{
    public async Task<Result> Handle(ChangeProjectMemberRoleCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        if (!EnumParsing.TryParseDefined<ProjectResponsibility>(request.Responsibility, out var responsibility))
        {
            return Error.Validation("member.responsibility.invalid", "Project responsibility is invalid.");
        }

        if (!IfMatchPreconditions.TryGet(
                request.ExpectedRowVersion,
                "member.if_match.required",
                out var expectedVersion,
                out var versionError))
        {
            return versionError;
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        await databaseLock.AcquireAsync(ProjectLocks.ForProject(request.ProjectId), cancellationToken);

        var actorMembership = await members.FindAsync(request.ProjectId, actorId, cancellationToken);
        var decision = await resourceAccess.AuthorizeAsync(
            ResourceAccessRequests.ForProject(ResourceOperation.MemberManage, actorId, request.ProjectId, actorMembership),
            cancellationToken);
        if (!decision.IsAllowed)
        {
            return decision.Error!;
        }

        if (request.UserId == actorId)
        {
            return Error.Forbidden("member.self_change", "You cannot change your own local responsibility.");
        }

        var target = await members.FindAsync(request.ProjectId, request.UserId, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("member.not_found", "Member was not found.");
        }

        if (!target.IsActive)
        {
            return Error.Conflict("member.inactive", "The member is inactive.");
        }

        if (target.Responsibility == responsibility)
        {
            return Error.Conflict("member.role_unchanged", "The member already has this responsibility.");
        }

        if (target.Responsibility == ProjectResponsibility.ProjectManager
            && responsibility != ProjectResponsibility.ProjectManager
            && await members.CountActiveManagersAsync(request.ProjectId, cancellationToken) <= 1)
        {
            return Error.Conflict(
                "project.last_manager",
                "The last active project manager cannot be demoted.");
        }

        try
        {
            target.ChangeResponsibility(responsibility);
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }

        members.SetExpectedRowVersion(target, expectedVersion);
        await accessVersions.IncrementAsync(target.UserId, cancellationToken);
        return Result.Success();
    }
}
