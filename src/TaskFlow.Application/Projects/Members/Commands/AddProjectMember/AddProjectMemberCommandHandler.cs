using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Projects.Members.Commands.AddProjectMember;

public sealed class AddProjectMemberCommandHandler(
    IProjectMemberRepository members,
    IResourceAccess resourceAccess,
    ICurrentUser currentUser,
    IRbacStore rbacStore,
    IUnitOfWork unitOfWork,
    IDatabaseLock databaseLock,
    IAccessVersionService accessVersions,
    TimeProvider timeProvider)
    : ICommandHandler<AddProjectMemberCommand, Guid>
{
    public async Task<Result<Guid>> Handle(AddProjectMemberCommand request, CancellationToken cancellationToken)
    {
        if (!ActorGuard.TryGetActor(currentUser, out var actorId, out var authError))
        {
            return authError;
        }

        if (request.UserId == Guid.Empty)
        {
            return Error.Validation("member.user_id.empty", "User id must not be empty.");
        }

        if (!EnumParsing.TryParseDefined<ProjectResponsibility>(request.Responsibility, out var responsibility))
        {
            return Error.Validation("member.responsibility.invalid", "Project responsibility is invalid.");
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

        var user = await rbacStore.FindUserAsync(request.UserId, cancellationToken);
        if (user is null)
        {
            return Error.NotFound("user.not_found", "User was not found.");
        }

        if (!user.IsActive || !user.IsEmailConfirmed)
        {
            return Error.Conflict("user.ineligible", "User must be active and email-confirmed.");
        }

        var now = timeProvider.GetUtcNow();
        var existing = await members.FindAsync(request.ProjectId, request.UserId, cancellationToken);
        if (existing is not null)
        {
            if (existing.IsActive)
            {
                return Error.Conflict("member.already_active", "The user is already an active member.");
            }

            if (!IfMatchPreconditions.TryGet(request.ExpectedRowVersion, "member.if_match.required", out var expectedVersion, out var versionError))
            {
                return versionError;
            }

            if (!existing.RowVersion.AsSpan().SequenceEqual(expectedVersion))
            {
                return ConcurrencyErrors.Member;
            }

            try
            {
                existing.Reactivate(responsibility, now);
            }
            catch (DomainException exception)
            {
                return DomainErrorMapping.ToError(exception);
            }

            await accessVersions.IncrementAsync(existing.UserId, cancellationToken);
            return existing.UserId;
        }

        try
        {
            var member = ProjectMember.Create(request.ProjectId, request.UserId, responsibility, now);
            members.Add(member);
            await accessVersions.IncrementAsync(member.UserId, cancellationToken);
            return member.UserId;
        }
        catch (DomainException exception)
        {
            return DomainErrorMapping.ToError(exception);
        }
    }
}
