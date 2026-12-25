using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Authorization;

public class SecurityMatrixTests
{
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid TaskId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();

    private static readonly GlobalRole[] RequiredRoles =
    [
        GlobalRole.SuperAdmin,
        GlobalRole.Admin,
        GlobalRole.ProjectManager,
        GlobalRole.TeamLeader,
        GlobalRole.Employee,
        GlobalRole.Viewer,
        GlobalRole.NoRole,
        GlobalRole.Anonymous,
    ];

    private static readonly ResourceOperation[] RequiredOperations =
    [
        ResourceOperation.ProjectRead,
        ResourceOperation.ProjectUpdate,
        ResourceOperation.ProjectDelete,
        ResourceOperation.MemberList,
        ResourceOperation.MemberManage,
        ResourceOperation.TaskRead,
        ResourceOperation.TaskCreate,
        ResourceOperation.TaskUpdate,
        ResourceOperation.TaskStatusChange,
        ResourceOperation.TaskAssign,
        ResourceOperation.TaskReopen,
    ];

    private static readonly ResourceOperation[] RequiredProjectOperations =
    [
        ResourceOperation.ProjectRead,
        ResourceOperation.ProjectUpdate,
        ResourceOperation.ProjectDelete,
        ResourceOperation.MemberList,
        ResourceOperation.MemberManage,
    ];

    private static readonly ResourceOperation[] RequiredTaskOperations =
    [
        ResourceOperation.TaskRead,
        ResourceOperation.TaskCreate,
        ResourceOperation.TaskUpdate,
        ResourceOperation.TaskStatusChange,
        ResourceOperation.TaskAssign,
        ResourceOperation.TaskReopen,
    ];

    private static readonly MatrixRelationship[] RequiredProjectRelationships =
    [
        MatrixRelationship.ActiveManager,
        MatrixRelationship.ActiveLeader,
        MatrixRelationship.ActiveEmployee,
        MatrixRelationship.ActiveViewer,
        MatrixRelationship.InactiveMember,
        MatrixRelationship.NonMember,
    ];

    private static readonly MatrixRelationship[] RequiredTaskRelationships =
    [
        MatrixRelationship.ActiveManager,
        MatrixRelationship.ActiveLeader,
        MatrixRelationship.ActiveViewer,
        MatrixRelationship.InactiveMember,
        MatrixRelationship.NonMember,
        MatrixRelationship.EmployeeOwnTask,
        MatrixRelationship.EmployeeOtherTask,
        MatrixRelationship.EmployeeUnassignedTask,
    ];

    public static TheoryData<MatrixCase> AllCases
    {
        get
        {
            var data = new TheoryData<MatrixCase>();
            foreach (var matrixCase in SecurityMatrixCases.All)
            {
                data.Add(matrixCase);
            }

            return data;
        }
    }

    public static TheoryData<GlobalRole, GlobalRole, string[]> RoleUnionCases => new()
    {
        {
            GlobalRole.Viewer,
            GlobalRole.TeamLeader,
            new[] { "Projects.Read", "Tasks.Read", "Tasks.Create", "Tasks.Assign", "Tasks.Update" }
        },
        {
            GlobalRole.Viewer,
            GlobalRole.Employee,
            new[] { "Projects.Read", "Tasks.Read", "Tasks.Update" }
        },
        {
            GlobalRole.Viewer,
            GlobalRole.ProjectManager,
            new[]
            {
                "Projects.Create", "Projects.Read", "Projects.Update", "Projects.Delete",
                "Members.Manage", "Tasks.Create", "Tasks.Read", "Tasks.Assign", "Tasks.Update",
            }
        },
        {
            GlobalRole.Viewer,
            GlobalRole.Viewer,
            new[] { "Projects.Read", "Tasks.Read" }
        },
        {
            GlobalRole.Admin,
            GlobalRole.ProjectManager,
            new[]
            {
                "Rbac.Read", "Users.Manage", "Roles.Assign", "RolePermissions.Manage",
                "Projects.Create", "Projects.Read", "Projects.Update", "Projects.Delete",
                "Members.Manage", "Tasks.Create", "Tasks.Read", "Tasks.Assign", "Tasks.Update",
            }
        },
    };

    [Theory]
    [MemberData(nameof(AllCases))]
    public void All_cases_match_the_independent_global_and_local_expectations(MatrixCase matrixCase)
    {
        var roleName = RoleName(matrixCase.Role);
        var hasGlobalCapability = RbacCatalog.IsWithinCeiling(roleName, matrixCase.RequiredPermissionCode);

        Assert.Equal(matrixCase.ExpectedGlobalCapability, hasGlobalCapability);

        var decision = ResourceAccessRules.Decide(BuildRequest(matrixCase));

        Assert.Equal(matrixCase.ExpectedLocalAllowed, decision.IsAllowed);
        if (matrixCase.ExpectedLocalAllowed)
        {
            Assert.Null(decision.Error);
        }
        else
        {
            Assert.NotNull(decision.Error);
            Assert.Equal(matrixCase.ExpectedLocalErrorType, decision.Error!.Type);
            Assert.Equal(matrixCase.ExpectedLocalErrorCode, decision.Error.Code);
        }
    }

    [Fact]
    public void All_case_ids_are_unique()
    {
        var duplicateCaseIds = SecurityMatrixCases.All
            .GroupBy(matrixCase => matrixCase.CaseId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

        Assert.Empty(duplicateCaseIds);
    }

    [Fact]
    public void Every_global_role_and_operation_is_covered()
    {
        var covered = SecurityMatrixCases.All
            .Select(matrixCase => (matrixCase.Role, matrixCase.Operation))
            .ToHashSet();

        var missing = RequiredRoles
            .SelectMany(role => RequiredOperations.Select(operation => (Role: role, Operation: operation)))
            .Where(pair => !covered.Contains(pair))
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void Required_lists_cover_every_enum_value()
    {
        // Guards against a new GlobalRole/ResourceOperation/MatrixRelationship being added to the enum but
        // silently omitted from the hand-authored required lists and the generated matrix.
        Assert.Equal(
            Enum.GetValues<GlobalRole>().OrderBy(role => role).ToArray(),
            RequiredRoles.OrderBy(role => role).ToArray());

        Assert.Equal(
            Enum.GetValues<ResourceOperation>().OrderBy(operation => operation).ToArray(),
            RequiredOperations.OrderBy(operation => operation).ToArray());

        Assert.Equal(
            Enum.GetValues<MatrixRelationship>().OrderBy(relationship => relationship).ToArray(),
            RequiredProjectRelationships
                .Concat(RequiredTaskRelationships)
                .Distinct()
                .OrderBy(relationship => relationship)
                .ToArray());
    }

    [Fact]
    public void Every_required_project_and_task_relationship_is_covered()
    {
        var projectPairs = SecurityMatrixCases.All
            .Where(matrixCase => RequiredProjectOperations.Contains(matrixCase.Operation))
            .Select(matrixCase => (matrixCase.Operation, matrixCase.Relationship))
            .ToHashSet();

        var missingProjectPairs = RequiredProjectOperations
            .SelectMany(operation => RequiredProjectRelationships.Select(relationship => (Operation: operation, Relationship: relationship)))
            .Where(pair => !projectPairs.Contains(pair))
            .ToArray();

        Assert.Empty(missingProjectPairs);

        var taskPairs = SecurityMatrixCases.All
            .Where(matrixCase => RequiredTaskOperations.Contains(matrixCase.Operation))
            .Select(matrixCase => (matrixCase.Operation, matrixCase.Relationship))
            .ToHashSet();

        var missingTaskPairs = RequiredTaskOperations
            .SelectMany(operation => RequiredTaskRelationships.Select(relationship => (Operation: operation, Relationship: relationship)))
            .Where(pair => !taskPairs.Contains(pair))
            .ToArray();

        Assert.Empty(missingTaskPairs);
    }

    [Fact]
    public void Required_role_operation_set_equals_the_generated_set()
    {
        var expected = RequiredRoles
            .SelectMany(role => RequiredOperations.Select(operation => (Role: role, Operation: operation)))
            .OrderBy(pair => pair.Role)
            .ThenBy(pair => pair.Operation)
            .ToArray();

        var actual = SecurityMatrixCases.All
            .Select(matrixCase => (Role: matrixCase.Role, Operation: matrixCase.Operation))
            .Distinct()
            .OrderBy(pair => pair.Role)
            .ThenBy(pair => pair.Operation)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_operation_has_a_known_required_permission()
    {
        foreach (var operation in RequiredOperations)
        {
            var found = SecurityMatrixCases.OperationPermission.TryGetValue(operation, out var permissionCode);
            Assert.True(found);
            Assert.True(RbacCatalog.TryGetPermission(permissionCode, out var permission));
            Assert.Equal(permissionCode, permission.Code);
        }
    }

    [Fact]
    public void Anonymous_precedes_capability_and_local_relationship()
    {
        var anonymousCases = SecurityMatrixCases.All
            .Where(matrixCase => matrixCase.Role == GlobalRole.Anonymous)
            .ToArray();

        Assert.NotEmpty(anonymousCases);
        Assert.All(anonymousCases, matrixCase =>
        {
            Assert.False(matrixCase.ExpectedGlobalCapability);
            Assert.False(matrixCase.ExpectedLocalAllowed);
            Assert.Equal(ErrorType.Unauthorized, matrixCase.ExpectedLocalErrorType);
            Assert.Equal("auth.unauthorized", matrixCase.ExpectedLocalErrorCode);

            var decision = ResourceAccessRules.Decide(BuildRequest(matrixCase));
            Assert.False(decision.IsAllowed);
            Assert.NotNull(decision.Error);
            Assert.Equal(ErrorType.Unauthorized, decision.Error!.Type);
            Assert.Equal("auth.unauthorized", decision.Error.Code);
        });
    }

    [Theory]
    [MemberData(nameof(RoleUnionCases))]
    public void Union_of_role_ceilings_matches_the_independent_expected_union(
        GlobalRole firstRole,
        GlobalRole secondRole,
        string[] expectedUnion)
    {
        var actualUnion = RbacCatalog.CeilingFor(RoleName(firstRole))
            .Concat(RbacCatalog.CeilingFor(RoleName(secondRole)))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            expectedUnion.OrderBy(code => code, StringComparer.Ordinal).ToArray(),
            actualUnion);
    }

    [Fact]
    public void Admin_alone_has_no_business_capability()
    {
        var adminCeiling = RbacCatalog.CeilingFor(RoleName(GlobalRole.Admin));

        Assert.NotEmpty(adminCeiling);
        Assert.All(adminCeiling, code => Assert.True(RbacCatalog.IsAdministrativeCode(code)));
        Assert.DoesNotContain(adminCeiling, code => RbacCatalog.IsBusinessCode(code));
    }

    [Fact]
    public void Global_capability_without_membership_is_denied_by_the_local_relationship()
    {
        var hasCapability = RbacCatalog.IsWithinCeiling(
            RoleName(GlobalRole.ProjectManager),
            SecurityMatrixCases.OperationPermission[ResourceOperation.ProjectRead]);

        var decision = ResourceAccessRules.Decide(BuildRequest(
            ResourceOperation.ProjectRead,
            MatrixRelationship.NonMember));

        Assert.True(hasCapability);
        Assert.False(decision.IsAllowed);
        Assert.NotNull(decision.Error);
        Assert.Equal(ErrorType.NotFound, decision.Error!.Type);
        Assert.Equal("project.not_found", decision.Error.Code);
    }

    [Fact]
    public void Relationship_without_global_capability_is_denied_by_the_capability_gate()
    {
        var hasCapability = RbacCatalog.IsWithinCeiling(
            RoleName(GlobalRole.Viewer),
            SecurityMatrixCases.OperationPermission[ResourceOperation.ProjectUpdate]);

        var localDecision = ResourceAccessRules.Decide(BuildRequest(
            ResourceOperation.ProjectUpdate,
            MatrixRelationship.ActiveManager));

        // The local relationship alone would allow the write; the global capability gate is what denies it.
        // The composed gate is exercised over HTTP in Phase11AccessBoundaryApiTests.
        Assert.False(hasCapability);
        Assert.True(localDecision.IsAllowed);
        Assert.Null(localDecision.Error);
    }

    private static string? RoleName(GlobalRole role) =>
        role is GlobalRole.NoRole or GlobalRole.Anonymous
            ? null
            : role.ToString();

    private static ResourceAccessRequest BuildRequest(MatrixCase matrixCase) =>
        BuildRequest(
            matrixCase.Operation,
            matrixCase.Relationship,
            matrixCase.Role == GlobalRole.Anonymous ? Guid.Empty : ActorId);

    private static ResourceAccessRequest BuildRequest(
        ResourceOperation operation,
        MatrixRelationship relationship,
        Guid? actorId = null)
    {
        var isProjectOperation = RequiredProjectOperations.Contains(operation);
        var kind = isProjectOperation ? ResourceKind.Project : ResourceKind.Task;
        var (responsibility, isActiveMember, assigneeId) = RelationshipFacts(relationship);

        return new ResourceAccessRequest(
            kind,
            operation,
            actorId ?? ActorId,
            ProjectId,
            responsibility,
            isActiveMember,
            kind == ResourceKind.Task ? TaskId : null,
            kind == ResourceKind.Task ? assigneeId : null,
            kind == ResourceKind.Task ? OtherUserId : null);
    }

    private static (ProjectResponsibility? Responsibility, bool IsActiveMember, Guid? AssigneeId) RelationshipFacts(
        MatrixRelationship relationship) =>
        relationship switch
        {
            MatrixRelationship.ActiveManager => (ProjectResponsibility.ProjectManager, true, OtherUserId),
            MatrixRelationship.ActiveLeader => (ProjectResponsibility.TeamLeader, true, OtherUserId),
            MatrixRelationship.ActiveEmployee => (ProjectResponsibility.Employee, true, OtherUserId),
            MatrixRelationship.ActiveViewer => (ProjectResponsibility.Viewer, true, OtherUserId),
            MatrixRelationship.InactiveMember => (ProjectResponsibility.Employee, false, OtherUserId),
            MatrixRelationship.NonMember => (null, false, OtherUserId),
            MatrixRelationship.EmployeeOwnTask => (ProjectResponsibility.Employee, true, ActorId),
            MatrixRelationship.EmployeeOtherTask => (ProjectResponsibility.Employee, true, OtherUserId),
            MatrixRelationship.EmployeeUnassignedTask => (ProjectResponsibility.Employee, true, null),
            _ => throw new ArgumentOutOfRangeException(nameof(relationship), relationship, "Unknown relationship."),
        };
}
