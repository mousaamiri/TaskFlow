namespace TaskFlow.Application.Authorization;

/// <summary>The kind of resource a record-level decision is about.</summary>
public enum ResourceKind
{
    Project = 1,
    Task = 2,
}

/// <summary>
/// Record-level operations. Each operation maps to one row of the access matrix; the global capability
/// required for the same endpoint is declared separately with <c>[RequiresPermission]</c>.
/// </summary>
public enum ResourceOperation
{
    ProjectRead = 1,
    ProjectUpdate = 2,
    ProjectDelete = 3,
    MemberList = 4,
    MemberManage = 5,
    TaskRead = 6,
    TaskCreate = 7,
    TaskUpdate = 8,
    TaskStatusChange = 9,
    TaskAssign = 10,
    TaskReopen = 11,
}
