using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Authorization;

/// <summary>
/// Dynamic <c>Permission:&lt;canonical-code&gt;</c> policy provider. Only fixed policy definitions are cached;
/// user decisions are always resolved per request by the scoped handler. Names outside the reserved
/// prefix, plus Default/Fallback, are delegated to the standard provider. Unknown, empty, malformed or
/// non-canonical names inside the reserved prefix fail closed without a 500 and without a permissive
/// fallback.
/// </summary>
internal sealed class PermissionPolicyProvider : IAuthorizationPolicyProvider
{
    private static readonly AuthorizationPolicy DenyPolicy =
        new AuthorizationPolicyBuilder().RequireAssertion(_ => false).Build();

    private readonly DefaultAuthorizationPolicyProvider _fallback;
    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _policies = new(StringComparer.Ordinal);

    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    {
        _fallback = new DefaultAuthorizationPolicyProvider(options);
    }

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!PermissionPolicyNames.IsReserved(policyName))
        {
            return _fallback.GetPolicyAsync(policyName);
        }

        var policy = _policies.GetOrAdd(policyName, static name =>
        {
            if (!PermissionPolicyNames.TryParse(name, out var permission))
            {
                return DenyPolicy;
            }

            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(permission.Code))
                .Build();
        });

        return Task.FromResult<AuthorizationPolicy?>(policy);
    }
}
