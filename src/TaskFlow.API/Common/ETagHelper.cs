using Microsoft.Net.Http.Headers;

namespace TaskFlow.API.Common;

/// <summary>Reads the If-Match header into a row version and formats row versions as quoted ETags.</summary>
internal static class ETagHelper
{
    /// <summary>Returns false only when the header is present but malformed; absent means null.</summary>
    public static bool TryReadIfMatch(HttpRequest request, out byte[]? version)
    {
        version = null;

        if (!request.Headers.TryGetValue(HeaderNames.IfMatch, out var rawValues))
        {
            return true;
        }

        var raw = rawValues.ToString().Trim();
        if (raw.Length == 0)
        {
            return true;
        }

        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            raw = raw[1..^1];
        }

        try
        {
            version = Convert.FromBase64String(raw);
            return version.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string Format(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";
}
