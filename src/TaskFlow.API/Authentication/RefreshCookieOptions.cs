using Microsoft.Extensions.Options;

namespace TaskFlow.API.Authentication;

/// <summary>Non-secret settings for the browser refresh cookie.</summary>
public sealed class RefreshCookieOptions
{
    public const string SectionName = "RefreshCookie";

    public string Name { get; set; } = "__Secure-tf_refresh";

    public string Path { get; set; } = "/api/auth";

    /// <summary>One of <c>Lax</c>, <c>Strict</c> or <c>None</c>. Use <c>None</c> only for a cross-site SPA.</summary>
    public string SameSite { get; set; } = "Lax";

    public bool Secure { get; set; } = true;
}

internal sealed class RefreshCookieOptionsValidator : IValidateOptions<RefreshCookieOptions>
{
    public ValidateOptionsResult Validate(string? name, RefreshCookieOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Name))
        {
            failures.Add("RefreshCookie:Name must be configured.");
        }
        if (string.IsNullOrWhiteSpace(options.Path) || !options.Path.StartsWith('/'))
        {
            failures.Add("RefreshCookie:Path must be an absolute path starting with '/'.");
        }
        else if (!options.Path.Equals("/api/auth", StringComparison.Ordinal)
            && !options.Path.StartsWith("/api/auth/", StringComparison.Ordinal))
        {
            failures.Add("RefreshCookie:Path must be scoped to '/api/auth'.");
        }

        if (!Enum.TryParse<Microsoft.AspNetCore.Http.SameSiteMode>(options.SameSite, ignoreCase: true, out var sameSite)
            || sameSite is not (Microsoft.AspNetCore.Http.SameSiteMode.Lax
                or Microsoft.AspNetCore.Http.SameSiteMode.Strict
                or Microsoft.AspNetCore.Http.SameSiteMode.None))
        {
            failures.Add("RefreshCookie:SameSite must be Lax, Strict or None.");
        }
        if (!options.Secure)
        {
            failures.Add("RefreshCookie:Secure must be true; the refresh cookie is only sent over HTTPS.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
