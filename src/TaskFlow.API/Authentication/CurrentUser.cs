using System.Security.Claims;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;

namespace TaskFlow.API.Authentication;

/// <summary>
/// Request-scoped adapter over <see cref="HttpContext.User"/>. It reads the validated principal on
/// demand and exposes only approved identity information to the Application layer.
/// </summary>
public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var value = IsAuthenticated ? Principal!.FindFirst(CustomClaimTypes.Subject)?.Value : null;
            return Guid.TryParse(value, out var userId) && userId != Guid.Empty ? userId : null;
        }
    }

    public string? UserName
    {
        get
        {
            var value = IsAuthenticated ? Principal!.FindFirst(CustomClaimTypes.Name)?.Value : null;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }

    public IReadOnlyCollection<string> Roles => IsAuthenticated
        ? Principal!.FindAll(CustomClaimTypes.Role)
            .Select(claim => claim.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray()
        : [];

    public IReadOnlyCollection<UserClaim> Claims => IsAuthenticated
        ? Principal!.Claims
            .Where(claim => ClaimPolicy.ExposedClaimTypes.Contains(claim.Type))
            .Select(claim => new UserClaim(claim.Type, claim.Value))
            .Distinct()
            .OrderBy(claim => claim.Type, StringComparer.Ordinal)
            .ThenBy(claim => claim.Value, StringComparer.Ordinal)
            .ToArray()
        : [];
}
