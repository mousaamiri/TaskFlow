using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Common.Security;

/// <summary>
/// Pure claim aggregation: applies source allowlists, deduplicates by type and value, resolves
/// single-valued conflicts by omitting the ambiguous claim, and appends trusted generated claims.
/// </summary>
public static class ClaimAggregator
{
    public static UserClaims Aggregate(
        string? displayName,
        bool emailConfirmed,
        IEnumerable<string> roles,
        IEnumerable<UserClaim> userClaims,
        IEnumerable<UserClaim> roleClaims)
    {
        var approvedRoles = roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        var valuesByType = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        AddAllowed(userClaims, ClaimPolicy.UserClaimAllowlist, valuesByType);
        AddAllowed(roleClaims, ClaimPolicy.RoleClaimAllowlist, valuesByType);

        var claims = new List<UserClaim>();
        foreach (var (type, values) in valuesByType.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (ClaimPolicy.MultiValuedClaimTypes.Contains(type))
            {
                claims.AddRange(values.Select(value => new UserClaim(type, value)));
            }
            else if (values.Count == 1)
            {
                claims.Add(new UserClaim(type, values.First()));
            }
            // A single-valued type with more than one distinct value is ambiguous: it is omitted
            // (fail closed for that claim) rather than picking an arbitrary value.
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            claims.Add(new UserClaim(CustomClaimTypes.Name, displayName.Trim()));
        }

        claims.Add(new UserClaim(CustomClaimTypes.EmailVerified, emailConfirmed ? "true" : "false"));

        return new UserClaims(approvedRoles, claims);
    }

    private static void AddAllowed(
        IEnumerable<UserClaim> source,
        IReadOnlySet<string> allowlist,
        Dictionary<string, SortedSet<string>> target)
    {
        foreach (var claim in source)
        {
            if (!allowlist.Contains(claim.Type))
            {
                continue;
            }

            var value = claim.Value?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (!target.TryGetValue(claim.Type, out var values))
            {
                values = new SortedSet<string>(StringComparer.Ordinal);
                target[claim.Type] = values;
            }

            values.Add(value);
        }
    }
}
