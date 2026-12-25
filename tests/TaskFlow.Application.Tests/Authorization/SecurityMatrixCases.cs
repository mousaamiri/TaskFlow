using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Tests.Authorization;

public enum GlobalRole
{
    SuperAdmin,
    Admin,
    ProjectManager,
    TeamLeader,
    Employee,
    Viewer,
    NoRole,
    Anonymous,
}

public enum MatrixRelationship
{
    ActiveManager,
    ActiveLeader,
    ActiveEmployee,
    ActiveViewer,
    InactiveMember,
    NonMember,
    EmployeeOwnTask,
    EmployeeOtherTask,
    EmployeeUnassignedTask,
}

public sealed record LocalExpectation(bool Allowed, ErrorType? ErrorType, string? ErrorCode);

public sealed record MatrixCase(
    string CaseId,
    GlobalRole Role,
    ResourceOperation Operation,
    MatrixRelationship Relationship,
    string RequiredPermissionCode,
    bool ExpectedGlobalCapability,
    bool ExpectedLocalAllowed,
    ErrorType? ExpectedLocalErrorType,
    string? ExpectedLocalErrorCode);

public static class SecurityMatrixCases
{
    public static IReadOnlyList<GlobalRole> Roles { get; } =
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

    public static IReadOnlyList<ResourceOperation> ProjectOperations { get; } =
    [
        ResourceOperation.ProjectRead,
        ResourceOperation.ProjectUpdate,
        ResourceOperation.ProjectDelete,
        ResourceOperation.MemberList,
        ResourceOperation.MemberManage,
    ];

    public static IReadOnlyList<ResourceOperation> TaskOperations { get; } =
    [
        ResourceOperation.TaskRead,
        ResourceOperation.TaskCreate,
        ResourceOperation.TaskUpdate,
        ResourceOperation.TaskStatusChange,
        ResourceOperation.TaskAssign,
        ResourceOperation.TaskReopen,
    ];

    public static IReadOnlyList<MatrixRelationship> ProjectRelationships { get; } =
    [
        MatrixRelationship.ActiveManager,
        MatrixRelationship.ActiveLeader,
        MatrixRelationship.ActiveEmployee,
        MatrixRelationship.ActiveViewer,
        MatrixRelationship.InactiveMember,
        MatrixRelationship.NonMember,
    ];

    public static IReadOnlyList<MatrixRelationship> TaskRelationships { get; } =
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

    public static IReadOnlyDictionary<GlobalRole, IReadOnlySet<string>> ExpectedCeilings { get; } =
        new Dictionary<GlobalRole, IReadOnlySet<string>>
        {
            [GlobalRole.SuperAdmin] = Codes(
                "Rbac.Read",
                "Users.Manage",
                "Roles.Assign",
                "Roles.AssignPrivileged",
                "RolePermissions.Manage",
                "Grants.Manage"),
            [GlobalRole.Admin] = Codes(
                "Rbac.Read",
                "Users.Manage",
                "Roles.Assign",
                "RolePermissions.Manage"),
            [GlobalRole.ProjectManager] = Codes(
                "Projects.Create",
                "Projects.Read",
                "Projects.Update",
                "Projects.Delete",
                "Members.Manage",
                "Tasks.Create",
                "Tasks.Read",
                "Tasks.Assign",
                "Tasks.Update"),
            [GlobalRole.TeamLeader] = Codes(
                "Projects.Read",
                "Tasks.Read",
                "Tasks.Create",
                "Tasks.Assign",
                "Tasks.Update"),
            [GlobalRole.Employee] = Codes(
                "Projects.Read",
                "Tasks.Read",
                "Tasks.Update"),
            [GlobalRole.Viewer] = Codes(
                "Projects.Read",
                "Tasks.Read"),
            [GlobalRole.NoRole] = Codes(),
            [GlobalRole.Anonymous] = Codes(),
        };

    public static IReadOnlyDictionary<ResourceOperation, string> OperationPermission { get; } =
        new Dictionary<ResourceOperation, string>
        {
            [ResourceOperation.ProjectRead] = "Projects.Read",
            [ResourceOperation.ProjectUpdate] = "Projects.Update",
            [ResourceOperation.ProjectDelete] = "Projects.Delete",
            [ResourceOperation.MemberList] = "Members.Manage",
            [ResourceOperation.MemberManage] = "Members.Manage",
            [ResourceOperation.TaskRead] = "Tasks.Read",
            [ResourceOperation.TaskCreate] = "Tasks.Create",
            [ResourceOperation.TaskUpdate] = "Tasks.Update",
            [ResourceOperation.TaskStatusChange] = "Tasks.Update",
            [ResourceOperation.TaskAssign] = "Tasks.Assign",
            [ResourceOperation.TaskReopen] = "Tasks.Update",
        };

    public static IReadOnlyDictionary<(ResourceOperation Operation, MatrixRelationship Relationship), LocalExpectation> ExpectedLocalDecision { get; } =
        new Dictionary<(ResourceOperation Operation, MatrixRelationship Relationship), LocalExpectation>
        {
            [(ResourceOperation.ProjectRead, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.ProjectRead, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.ProjectRead, MatrixRelationship.ActiveEmployee)] = Allow(),
            [(ResourceOperation.ProjectRead, MatrixRelationship.ActiveViewer)] = Allow(),
            [(ResourceOperation.ProjectRead, MatrixRelationship.InactiveMember)] = NotFound("project.not_found"),
            [(ResourceOperation.ProjectRead, MatrixRelationship.NonMember)] = NotFound("project.not_found"),

            [(ResourceOperation.ProjectUpdate, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.ProjectUpdate, MatrixRelationship.ActiveLeader)] = Forbidden(),
            [(ResourceOperation.ProjectUpdate, MatrixRelationship.ActiveEmployee)] = Forbidden(),
            [(ResourceOperation.ProjectUpdate, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.ProjectUpdate, MatrixRelationship.InactiveMember)] = NotFound("project.not_found"),
            [(ResourceOperation.ProjectUpdate, MatrixRelationship.NonMember)] = NotFound("project.not_found"),

            [(ResourceOperation.ProjectDelete, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.ProjectDelete, MatrixRelationship.ActiveLeader)] = Forbidden(),
            [(ResourceOperation.ProjectDelete, MatrixRelationship.ActiveEmployee)] = Forbidden(),
            [(ResourceOperation.ProjectDelete, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.ProjectDelete, MatrixRelationship.InactiveMember)] = NotFound("project.not_found"),
            [(ResourceOperation.ProjectDelete, MatrixRelationship.NonMember)] = NotFound("project.not_found"),

            [(ResourceOperation.MemberList, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.MemberList, MatrixRelationship.ActiveLeader)] = Forbidden(),
            [(ResourceOperation.MemberList, MatrixRelationship.ActiveEmployee)] = Forbidden(),
            [(ResourceOperation.MemberList, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.MemberList, MatrixRelationship.InactiveMember)] = NotFound("project.not_found"),
            [(ResourceOperation.MemberList, MatrixRelationship.NonMember)] = NotFound("project.not_found"),

            [(ResourceOperation.MemberManage, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.MemberManage, MatrixRelationship.ActiveLeader)] = Forbidden(),
            [(ResourceOperation.MemberManage, MatrixRelationship.ActiveEmployee)] = Forbidden(),
            [(ResourceOperation.MemberManage, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.MemberManage, MatrixRelationship.InactiveMember)] = NotFound("project.not_found"),
            [(ResourceOperation.MemberManage, MatrixRelationship.NonMember)] = NotFound("project.not_found"),

            [(ResourceOperation.TaskRead, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskRead, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskRead, MatrixRelationship.ActiveViewer)] = Allow(),
            [(ResourceOperation.TaskRead, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskRead, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskRead, MatrixRelationship.EmployeeOwnTask)] = Allow(),
            [(ResourceOperation.TaskRead, MatrixRelationship.EmployeeOtherTask)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskRead, MatrixRelationship.EmployeeUnassignedTask)] = NotFound("task.not_found"),

            [(ResourceOperation.TaskCreate, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskCreate, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskCreate, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.TaskCreate, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskCreate, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskCreate, MatrixRelationship.EmployeeOwnTask)] = Forbidden(),
            [(ResourceOperation.TaskCreate, MatrixRelationship.EmployeeOtherTask)] = Forbidden(),
            [(ResourceOperation.TaskCreate, MatrixRelationship.EmployeeUnassignedTask)] = Forbidden(),

            [(ResourceOperation.TaskUpdate, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.EmployeeOwnTask)] = Forbidden(),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.EmployeeOtherTask)] = Forbidden(),
            [(ResourceOperation.TaskUpdate, MatrixRelationship.EmployeeUnassignedTask)] = Forbidden(),

            [(ResourceOperation.TaskStatusChange, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.EmployeeOwnTask)] = Allow(),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.EmployeeOtherTask)] = Forbidden(),
            [(ResourceOperation.TaskStatusChange, MatrixRelationship.EmployeeUnassignedTask)] = Forbidden(),

            [(ResourceOperation.TaskAssign, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskAssign, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskAssign, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.TaskAssign, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskAssign, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskAssign, MatrixRelationship.EmployeeOwnTask)] = Forbidden(),
            [(ResourceOperation.TaskAssign, MatrixRelationship.EmployeeOtherTask)] = Forbidden(),
            [(ResourceOperation.TaskAssign, MatrixRelationship.EmployeeUnassignedTask)] = Forbidden(),

            [(ResourceOperation.TaskReopen, MatrixRelationship.ActiveManager)] = Allow(),
            [(ResourceOperation.TaskReopen, MatrixRelationship.ActiveLeader)] = Allow(),
            [(ResourceOperation.TaskReopen, MatrixRelationship.ActiveViewer)] = Forbidden(),
            [(ResourceOperation.TaskReopen, MatrixRelationship.InactiveMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskReopen, MatrixRelationship.NonMember)] = NotFound("task.not_found"),
            [(ResourceOperation.TaskReopen, MatrixRelationship.EmployeeOwnTask)] = Forbidden(),
            [(ResourceOperation.TaskReopen, MatrixRelationship.EmployeeOtherTask)] = Forbidden(),
            [(ResourceOperation.TaskReopen, MatrixRelationship.EmployeeUnassignedTask)] = Forbidden(),
        };

    public static IReadOnlyList<MatrixCase> All { get; } = BuildAll();

    private static IReadOnlySet<string> Codes(params string[] codes) =>
        codes.ToHashSet(StringComparer.Ordinal);

    private static LocalExpectation Allow() => new(true, null, null);

    private static LocalExpectation NotFound(string errorCode) =>
        new(false, ErrorType.NotFound, errorCode);

    private static LocalExpectation Forbidden() =>
        new(false, ErrorType.Forbidden, "resource.forbidden");

    private static LocalExpectation Unauthorized() =>
        new(false, ErrorType.Unauthorized, "auth.unauthorized");

    private static IReadOnlyList<MatrixCase> BuildAll()
    {
        var cases = new List<MatrixCase>();

        foreach (var role in Roles)
        {
            foreach (var operation in ProjectOperations)
            {
                foreach (var relationship in ProjectRelationships)
                {
                    cases.Add(CreateCase(role, operation, relationship));
                }
            }

            foreach (var operation in TaskOperations)
            {
                foreach (var relationship in TaskRelationships)
                {
                    cases.Add(CreateCase(role, operation, relationship));
                }
            }
        }

        return cases;
    }

    private static MatrixCase CreateCase(
        GlobalRole role,
        ResourceOperation operation,
        MatrixRelationship relationship)
    {
        var requiredPermissionCode = OperationPermission[operation];
        var expectedGlobalCapability = ExpectedCeilings[role].Contains(requiredPermissionCode);
        var localExpectation = role == GlobalRole.Anonymous
            ? Unauthorized()
            : ExpectedLocalDecision[(operation, relationship)];

        return new MatrixCase(
            $"P11-M-{role}-{operation}-{relationship}",
            role,
            operation,
            relationship,
            requiredPermissionCode,
            expectedGlobalCapability,
            localExpectation.Allowed,
            localExpectation.ErrorType,
            localExpectation.ErrorCode);
    }
}
