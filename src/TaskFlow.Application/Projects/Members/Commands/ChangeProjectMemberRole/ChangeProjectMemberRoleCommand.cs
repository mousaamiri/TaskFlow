using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Members.Commands.ChangeProjectMemberRole;

/// <summary>Changes a member's local responsibility; never touches Identity roles.</summary>
[RequiresPermission(PermissionCodes.MembersManage)]
public sealed record ChangeProjectMemberRoleCommand(
    Guid ProjectId,
    Guid UserId,
    string? Responsibility,
    byte[]? ExpectedRowVersion) : ICommand, IConcurrencyErrorSource
{
    public Error ConcurrencyError => ConcurrencyErrors.Member;
}
