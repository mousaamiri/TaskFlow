using TaskFlow.Application.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Authorization;

/// <summary>
/// The server-loaded facts needed for one record-level decision. The actor id always comes from the
/// validated principal; ids from the route or body are only the target.
/// </summary>
public sealed record ResourceAccessRequest(
    ResourceKind Kind,
    ResourceOperation Operation,
    Guid ActorId,
    Guid ProjectId,
    ProjectResponsibility? LocalResponsibility,
    bool IsActiveMember,
    Guid? TaskId = null,
    Guid? TaskAssigneeId = null,
    Guid? TaskCreatedBy = null);

/// <summary>Outcome of a record-level decision: allowed, or denied with a typed error.</summary>
public sealed record ResourceAccessDecision(bool IsAllowed, Error? Error)
{
    public static ResourceAccessDecision Allowed() => new(true, null);

    public static ResourceAccessDecision Denied(Error error) => new(false, error);
}
