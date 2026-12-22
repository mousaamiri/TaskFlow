using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Projects.Members.Queries.GetProjectMembers;

/// <summary>Reads one page of project members. Requires active local management and Members.Manage.</summary>
[RequiresPermission(PermissionCodes.MembersManage)]
public sealed record GetProjectMembersQuery(
    Guid ProjectId,
    int? Offset,
    int? PageSize,
    bool? IsActive = null) : IQuery<PagedResult<ProjectMemberDto>>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}
