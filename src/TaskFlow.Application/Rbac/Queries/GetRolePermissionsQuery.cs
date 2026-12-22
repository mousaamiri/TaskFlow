using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac.Queries;

/// <summary>Lists the effective permission codes mapped to one managed role. Requires <c>Rbac.Read</c>.</summary>
[RequiresPermission(PermissionCodes.RbacRead)]
public sealed record GetRolePermissionsQuery(Guid RoleId) : IQuery<RolePermissionsDto>;

public sealed class GetRolePermissionsQueryHandler(IRbacStore store)
    : IQueryHandler<GetRolePermissionsQuery, RolePermissionsDto>
{
    public async Task<Result<RolePermissionsDto>> Handle(
        GetRolePermissionsQuery request,
        CancellationToken cancellationToken)
    {
        var role = await store.FindRoleByIdAsync(request.RoleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("role.not_found", "Role was not found.");
        }

        var codes = await store.GetRolePermissionCodesAsync(request.RoleId, cancellationToken);
        var effective = codes
            .Select(RbacCatalog.CanonicalCode)
            .Where(code => code is not null && RbacCatalog.IsWithinCeiling(role.Name, code))
            .Select(code => code!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        return new RolePermissionsDto(role.Id, role.Name, effective);
    }
}
