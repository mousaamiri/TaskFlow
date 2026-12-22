using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>Lists the permission catalog. Requires <c>Rbac.Read</c>.</summary>
[RequiresPermission(PermissionCodes.RbacRead)]
public sealed record GetPermissionsQuery : IQuery<IReadOnlyList<PermissionDto>>;

public sealed class GetPermissionsQueryHandler(IRbacStore store)
    : IQueryHandler<GetPermissionsQuery, IReadOnlyList<PermissionDto>>
{
    public async Task<Result<IReadOnlyList<PermissionDto>>> Handle(
        GetPermissionsQuery request,
        CancellationToken cancellationToken)
    {
        var permissions = await store.ListPermissionsAsync(cancellationToken);
        IReadOnlyList<PermissionDto> result = permissions
            .OrderBy(permission => permission.Code, StringComparer.Ordinal)
            .Select(permission => new PermissionDto(permission.Code, permission.Description, permission.IsAdministrative))
            .ToArray();
        return Result<IReadOnlyList<PermissionDto>>.Success(result);
    }
}
