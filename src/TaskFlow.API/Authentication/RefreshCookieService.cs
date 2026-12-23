using Microsoft.Extensions.Options;

namespace TaskFlow.API.Authentication;

/// <summary>Writes and clears the HttpOnly refresh cookie with the configured transport attributes.</summary>
public sealed class RefreshCookieService(IOptions<RefreshCookieOptions> options)
{
    private readonly RefreshCookieOptions _options = options.Value;

    public string Name => _options.Name;

    public void Append(HttpResponse response, string rawToken, DateTimeOffset expiresAtUtc) =>
        response.Cookies.Append(Name, rawToken, BuildOptions(expiresAtUtc));

    public void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, BuildOptions(DateTimeOffset.UnixEpoch));

    private CookieOptions BuildOptions(DateTimeOffset expiresAtUtc) => new()
    {
        HttpOnly = true,
        Secure = _options.Secure,
        SameSite = Enum.Parse<SameSiteMode>(_options.SameSite, ignoreCase: true),
        Path = _options.Path,
        Expires = expiresAtUtc,
        IsEssential = true,
    };
}
