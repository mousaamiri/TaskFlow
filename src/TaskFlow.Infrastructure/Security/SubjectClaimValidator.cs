using System.Security.Claims;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.Infrastructure.Security;

/// <summary>
/// Validates that the authenticated principal carries exactly one unambiguous, non-empty subject
/// identifier that parses to a non-empty Guid. Tokens with a missing, duplicate or malformed subject
/// are rejected at the authentication boundary.
/// </summary>
internal static class SubjectClaimValidator
{
    public static bool IsValid(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var subjects = principal.FindAll(CustomClaimTypes.Subject).ToArray();
        if (subjects.Length != 1)
        {
            return false;
        }

        var value = subjects[0].Value;
        return !string.IsNullOrWhiteSpace(value)
            && string.Equals(value, value.Trim(), StringComparison.Ordinal)
            && Guid.TryParse(value, out var userId)
            && userId != Guid.Empty;
    }
}
