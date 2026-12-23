using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Contracts;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>Creates confirmed test accounts and logs them in through the real API.</summary>
internal static class TestUsers
{
    public const string Password = "Test-Password1!";

    public static async Task<ApplicationUser> CreateAsync(
        WebApplicationFactory<Program> factory,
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

        return user;
    }

    public static async Task<string> LoginAsync(HttpClient client, ApplicationUser user)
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
        var token = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(token);
        return token.AccessToken;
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
        var now = DateTimeOffset.UtcNow;
        var session = RefreshSession.Create(Guid.NewGuid(), userId, version, now, now.AddDays(14));
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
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
