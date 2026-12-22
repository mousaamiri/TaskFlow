using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Members.Commands.DeactivateProjectMember;

/// <summary>Deactivates a membership without deleting it, preserving completed task history.</summary>
[RequiresPermission(PermissionCodes.MembersManage)]
public sealed record DeactivateProjectMemberCommand(
    Guid ProjectId,
    Guid UserId,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Member;
}
