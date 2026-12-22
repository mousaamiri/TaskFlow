using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Members.Commands.AddProjectMember;

/// <summary>Adds a user to the project or reactivates an inactive membership with a local responsibility.</summary>
[RequiresPermission(PermissionCodes.MembersManage)]
public sealed record AddProjectMemberCommand(Guid ProjectId, Guid UserId, string? Responsibility, byte[]? ExpectedRowVersion = null)
    : ICommand<Guid>, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Member;
}
