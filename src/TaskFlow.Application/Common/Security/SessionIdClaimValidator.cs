using System.Security.Claims;

namespace TaskFlow.Application.Common.Security;

/// <summary>
/// Validates the shape of the issuer-controlled <c>sid</c> claim: exactly one canonical, non-empty GUID
/// in <c>N</c> format. The live session lookup happens later in the API middleware so a database failure
/// can surface as 500 rather than being reported as an authentication failure.
/// </summary>
public static class SessionIdClaimValidator
{
    public static bool TryRead(ClaimsPrincipal? principal, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        if (principal is null)
        {
            return false;
        }

        var claims = principal.FindAll(CustomClaimTypes.SessionId);
        if (claims.Count() != 1)
        {
            return false;
        }

        return TryParse(claims.Single().Value, out sessionId);
    }

    public static bool TryParse(string? value, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        if (string.IsNullOrEmpty(value) || value.Length != 32)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        if (!Guid.TryParseExact(value, "N", out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        sessionId = parsed;
        return true;
    }
}
