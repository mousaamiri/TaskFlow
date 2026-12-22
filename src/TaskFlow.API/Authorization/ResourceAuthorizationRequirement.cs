using Microsoft.AspNetCore.Authorization;
using TaskFlow.Application.Authorization;

namespace TaskFlow.API.Authorization;

/// <summary>Requires one record-level operation to be allowed by the shared Application access matrix.</summary>
public sealed class ResourceAuthorizationRequirement(ResourceOperation operation) : IAuthorizationRequirement
{
    public ResourceOperation Operation { get; } = operation;
}

/// <summary>The server-loaded resource facts passed to <c>IAuthorizationService.AuthorizeAsync</c>.</summary>
public sealed class ResourceAuthorizationResource(ResourceAccessRequest request)
{
    public ResourceAccessRequest Request { get; } = request;
}
