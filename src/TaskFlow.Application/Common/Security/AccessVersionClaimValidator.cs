using System.Globalization;
using System.Security.Claims;

namespace TaskFlow.Application.Common.Security;

/// <summary>
/// Validates that an authenticated principal carries exactly one canonical, positive <c>access_version</c>
/// claim. Missing, empty, padded, signed, zero, negative, overflowing, non-canonical or duplicated values are
/// rejected. A token without a valid access version is never accepted with a default.
/// </summary>
public static class AccessVersionClaimValidator
{
    public static bool TryRead(ClaimsPrincipal? principal, out long accessVersion)
    {
        accessVersion = 0;
        if (principal is null)
        {
            return false;
        }

        var claims = principal.FindAll(CustomClaimTypes.AccessVersion).ToArray();
        if (claims.Length != 1)
        {
            return false;
        }

        var raw = claims[0].Value;
        if (string.IsNullOrEmpty(raw) || !string.Equals(raw, raw.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
        {
            return false;
        }

        // Reject non-canonical forms such as leading zeros ("01") so a version has one representation.
        if (!string.Equals(raw, parsed.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            return false;
        }

        accessVersion = parsed;
        return true;
    }
}
