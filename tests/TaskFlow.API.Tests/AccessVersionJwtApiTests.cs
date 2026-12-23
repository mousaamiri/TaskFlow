using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class AccessVersionJwtApiTests(TaskFlowApiFactory factory)
{
    private static HttpRequestMessage GetMe(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response, string token)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Location"));
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase));

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, body, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(body);
        var problem = document.RootElement;
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.Equal("auth.unauthorized", problem.GetProperty("code").GetString());
    }

    private async Task<ApplicationUser> CreateUserAsync() => await TestUsers.CreateAsync(factory);

    private async Task<string> MintTokenAsync(ApplicationUser user)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        return JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId);
    }

    private async Task AssertRejectedAsync(string token)
    {
        using var client = factory.CreateClient();
        using var request = GetMe(token);
        using var response = await client.SendAsync(request);
        await AssertUnauthorizedAsync(response, token);
    }

    [Fact]
    public async Task Current_access_version_returns_200()
    {
        var user = await CreateUserAsync();
        var token = await MintTokenAsync(user);
        using var client = factory.CreateClient();
        using var request = GetMe(token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(user.Id, me.UserId);
    }

    [Fact]
    public async Task Public_login_is_not_blocked_by_a_stale_bearer_header()
    {
        var user = await CreateUserAsync();
        var staleToken = JwtTestTokens.CreateValid(user.Id, 999);
        using var client = factory.CreateClient();
        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(csrf);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleToken);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Missing_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithoutAccessVersion(user.Id);

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Empty_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, string.Empty);

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Non_numeric_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, "abc");

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Negative_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, "-1");

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Zero_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, "0");

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Overflowing_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, "99999999999999999999999");

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Leading_zero_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithAccessVersionValue(user.Id, "01");

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Duplicate_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = JwtTestTokens.CreateWithDuplicateAccessVersion(user.Id);

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Stale_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var token = await MintTokenAsync(user);
        using (var scope = factory.Services.CreateScope())
        {
            var accessVersions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await accessVersions.IncrementAsync(user.Id, CancellationToken.None);
        }

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Future_access_version_returns_401()
    {
        var user = await CreateUserAsync();
        var currentVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var liveSession = await TestUsers.CreateSessionAsync(factory, user.Id, currentVersion);
        var liveToken = JwtTestTokens.CreateValid(user.Id, currentVersion, liveSession);
        using (var client = factory.CreateClient())
        using (var request = GetMe(liveToken))
        using (var response = await client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // The session row matches the future version so the sid check passes and only the version check rejects.
        var futureSession = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion: 99);
        var futureToken = JwtTestTokens.CreateValid(user.Id, 99, futureSession);

        await AssertRejectedAsync(futureToken);
    }

    [Fact]
    public async Task Deleted_user_returns_401()
    {
        var token = JwtTestTokens.CreateValid(Guid.NewGuid(), 1);

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Disabled_user_returns_401()
    {
        var user = await CreateUserAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            await db.Users
                .Where(candidate => candidate.Id == user.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.IsActive, false));
        }

        var token = await MintTokenAsync(user);

        await AssertRejectedAsync(token);
    }

    [Fact]
    public async Task Unconfirmed_user_returns_401()
    {
        var user = await CreateUserAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            await db.Users
                .Where(candidate => candidate.Id == user.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.EmailConfirmed, false));
        }

        var token = await MintTokenAsync(user);

        await AssertRejectedAsync(token);
    }
}
