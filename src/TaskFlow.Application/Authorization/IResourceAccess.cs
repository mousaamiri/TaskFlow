namespace TaskFlow.Application.Authorization;

/// <summary>
/// Record-level authorization contract. The outer (API) adapter resolves the decision through ASP.NET
/// authorization using the validated principal and the server-loaded resource; non-HTTP callers must
/// still provide a trusted identity or the decision is denied.
/// </summary>
public interface IResourceAccess
{
    Task<ResourceAccessDecision> AuthorizeAsync(
        ResourceAccessRequest request,
        CancellationToken cancellationToken);
}
