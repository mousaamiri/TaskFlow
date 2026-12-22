using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac;

/// <summary>Outcome of a permission decision: either allowed or denied with a typed error.</summary>
public sealed record PermissionDecision(bool IsAllowed, Error? Error)
{
    public static PermissionDecision Allowed() => new(true, null);

    public static PermissionDecision Denied(Error error) => new(false, error);
}
