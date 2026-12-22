using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>Lists the managed roles. Requires <c>Rbac.Read</c>.</summary>
[RequiresPermission(PermissionCodes.RbacRead)]
public sealed record GetRolesQuery : IQuery<IReadOnlyList<RoleDto>>;

public sealed class GetRolesQueryHandler(IRbacStore store)
    : IQueryHandler<GetRolesQuery, IReadOnlyList<RoleDto>>
{
    public async Task<Result<IReadOnlyList<RoleDto>>> Handle(GetRolesQuery request, CancellationToken cancellationToken)
    {
        var roles = await store.ListRolesAsync(cancellationToken);
        IReadOnlyList<RoleDto> result = roles
            .OrderBy(role => role.Name, StringComparer.Ordinal)
            .Select(role => new RoleDto(role.Id, role.Name, role.IsPrivileged))
            .ToArray();
        return Result<IReadOnlyList<RoleDto>>.Success(result);
    }
}
