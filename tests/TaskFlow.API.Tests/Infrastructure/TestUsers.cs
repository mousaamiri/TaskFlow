using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Contracts;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>Creates confirmed test accounts and logs them in through the real API.</summary>
internal static class TestUsers
{
    public const string Password = "Test-Password1!";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> AuthenticatorKeys = new();

    internal static bool TryGetAuthenticatorKey(Guid userId, out string key) =>
        AuthenticatorKeys.TryGetValue(userId, out key!);

    private sealed record LoginEnvelope(
        string? AccessToken,
        string? TokenType,
        DateTimeOffset? ExpiresAtUtc,
        string? Status,
        string? ChallengeToken);

    public static async Task<ApplicationUser> CreateAsync(
        WebApplicationFactory<Program> factory,
        params string[] roles)
        => await CreateAsync(factory, twoFactorForPrivileged: true, roles);

    /// <summary>
    /// Creates a confirmed account with the given roles without seeding a second factor. Used by Phase 10
    /// tests that exercise the real v0.9-era administrator enrollment path.
    /// </summary>
    public static async Task<ApplicationUser> CreateWithoutTwoFactorAsync(
        WebApplicationFactory<Program> factory,
        params string[] roles)
        => await CreateAsync(factory, twoFactorForPrivileged: false, roles);

    private static async Task<ApplicationUser> CreateAsync(
        WebApplicationFactory<Program> factory,
        bool twoFactorForPrivileged,
        params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            EmailConfirmed = true,
        };

        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(error => error.Description)));

        foreach (var role in roles)
        {
            var added = await users.AddToRoleAsync(user, role);
            Assert.True(added.Succeeded, string.Join(", ", added.Errors.Select(error => error.Description)));
        }

        // Privileged roles are subject to mandatory 2FA. Seed a real authenticator factor and recovery codes
        // through UserManager (the same store the API uses) so tests that only need an authenticated admin do
        // not spend the shared login rate-limit budget; tests that exercise the enrollment flow use the API.
        if (twoFactorForPrivileged && roles.Any(RbacCatalog.IsPrivilegedRole))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            var key = await users.GetAuthenticatorKeyAsync(user);
            Assert.False(string.IsNullOrWhiteSpace(key));
            var enabled = await users.SetTwoFactorEnabledAsync(user, true);
            Assert.True(enabled.Succeeded);
            var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
            Assert.NotNull(codes);
            AuthenticatorKeys[user.Id] = key!;
        }

        return user;
    }

    public static async Task<string> LoginAsync(HttpClient client, ApplicationUser user, bool expectTwoFactor = false)
    {
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(csrf);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = JsonSerializer.Deserialize<LoginEnvelope>(await response.Content.ReadAsStringAsync(), JsonSerializerOptions.Web);
        Assert.NotNull(envelope);
        if (string.Equals(envelope.Status, "authenticated", StringComparison.Ordinal))
        {
            Assert.False(
                expectTwoFactor,
                "A privileged account must not receive an authenticated session before completing the second factor.");
            Assert.False(string.IsNullOrWhiteSpace(envelope.AccessToken));
            return envelope.AccessToken!;
        }

        Assert.Equal("requiresTwoFactor", envelope.Status);
        Assert.True(
            string.IsNullOrWhiteSpace(envelope.AccessToken),
            "The two-factor challenge response must not carry an access token.");
        Assert.False(string.IsNullOrWhiteSpace(envelope.ChallengeToken));
        Assert.True(
            AuthenticatorKeys.TryGetValue(user.Id, out var authenticatorKey),
            "The user has no cached authenticator key; create privileged test users through TestUsers.CreateAsync.");
        var code = TotpHelper.Compute(authenticatorKey!, DateTimeOffset.UtcNow);
        using var complete = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login/2fa")
        {
            Content = JsonContent.Create(new { challengeToken = envelope.ChallengeToken, code }),
        };
        complete.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        using var completed = await client.SendAsync(complete);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var session = await completed.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(session);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        return session.AccessToken;
    }

    /// <summary>
    /// Inserts a live session family for the user so a minted access token carrying its <c>sid</c> passes the
    /// session-freshness middleware without spending the shared login rate-limit budget.
    /// </summary>
    public static async Task<Guid> CreateSessionAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        long? accessVersion = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var version = accessVersion ?? await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.AccessVersion)
            .SingleAsync();
        var privileged = await HasPrivilegedRoleAsync(db, userId);
        var now = DateTimeOffset.UtcNow;
        var session = RefreshSession.Create(Guid.NewGuid(), userId, version, now, now.AddDays(14), privileged);
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private static async Task<bool> HasPrivilegedRoleAsync(TaskFlowDbContext db, Guid userId)
    {
        var privilegedNames = new[]
        {
            RbacCatalog.SuperAdmin.ToUpperInvariant(),
            RbacCatalog.Admin.ToUpperInvariant(),
        };
        return await (
            from userRole in db.UserRoles.AsNoTracking()
            join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userRole.UserId == userId
                && role.NormalizedName != null
                && privilegedNames.Contains(role.NormalizedName)
            select role.Id
        ).AnyAsync();
    }

    public static async Task<long> GetAccessVersionAsync(
        WebApplicationFactory<Program> factory,
        Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.AccessVersion)
            .SingleAsync();
    }

    /// <summary>Logs the user in again through the real login endpoint and replaces the client's bearer token.</summary>
    public static async Task ReloginAsync(HttpClient client, ApplicationUser user)
    {
        var token = await LoginAsync(client, user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>
    /// Builds a client carrying a freshly minted, correctly signed token bound to the user's current persisted
    /// access version. It still passes through the real JWT and freshness validation but avoids spending the
    /// shared login rate-limit budget in large scenario setups.
    /// </summary>
    public static async Task<HttpClient> CreateMintedClientAsync(
        WebApplicationFactory<Program> factory,
        ApplicationUser user)
    {
        var accessVersion = await GetAccessVersionAsync(factory, user.Id);
        var sessionId = await CreateSessionAsync(factory, user.Id, accessVersion);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));
        return client;
    }

    public static async Task<HttpClient> CreateAuthorizedClientAsync(
        WebApplicationFactory<Program> factory,
        params string[] roles)
    {
        var user = await CreateAsync(factory, roles);
        var client = factory.CreateClient();
        var token = await LoginAsync(client, user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static async Task<HttpClient> CreateClientForUserAsync(
        WebApplicationFactory<Program> factory,
        ApplicationUser user)
    {
        var client = factory.CreateClient();
        var token = await LoginAsync(client, user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
