namespace TaskFlow.Domain.Projects;

/// <summary>
/// The local responsibility a user holds inside one project. It is a scope ceiling on top of the global
/// RBAC capability and never grants a global permission or an Identity role by itself.
/// </summary>
public enum ProjectResponsibility
{
    ProjectManager = 1,
    TeamLeader = 2,
    Employee = 3,
    Viewer = 4,
}
