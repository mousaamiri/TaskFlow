using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class AuthApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Account_lifecycle_keeps_failures_and_rejects_token_replay()
    {
        var mail = new TestMail();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices((_, services) => services.AddSingleton<IAccountMail>(mail)));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = $"{Guid.NewGuid():N}@example.com";
        const string password = "Test-Old-Password1!";
        const string newPassword = "Test-New-Password2!";
        async Task<string> GetCsrfAsync()
        {
            using var response = await client.GetAsync("/api/auth/csrf");
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<CsrfTokenResponse>();
            Assert.NotNull(body);
            return body.CsrfToken;
        }

        async Task Post(string path, object body, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/" + path)
            {
                Content = JsonContent.Create(body),
            };
            if (path == "login")
            {
                request.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync());
            }

            using var response = await client.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            if (expected == HttpStatusCode.Unauthorized)
            {
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal("auth.denied", document.RootElement.GetProperty("code").GetString());
            }
        }

        async Task<string> LoginForToken(string passwordValue)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { email, password = passwordValue }),
            };
            request.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync());
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var setCookie = response.Headers
                .GetValues("Set-Cookie")
                .Single(value => value.StartsWith("__Secure-tf_refresh=", StringComparison.Ordinal));
            var refreshValue = setCookie.Split(';', 2)[0]["__Secure-tf_refresh=".Length..];
            Assert.False(string.IsNullOrEmpty(refreshValue));
            Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/api/auth", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("expires=", setCookie, StringComparison.OrdinalIgnoreCase);
            var rawBody = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(refreshValue, rawBody, StringComparison.Ordinal);
            var token = JsonSerializer.Deserialize<LoginResponse>(rawBody, JsonSerializerOptions.Web);
            Assert.NotNull(token);
            Assert.Equal("Bearer", token.TokenType);
            Assert.False(string.IsNullOrWhiteSpace(token.AccessToken));
            Assert.True(token.ExpiresAtUtc > DateTimeOffset.UtcNow);
            var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token.AccessToken);
            var tokenExpiresAt = new DateTimeOffset(DateTime.SpecifyKind(jwt.ValidTo, DateTimeKind.Utc));
            Assert.True(
                (tokenExpiresAt - token.ExpiresAtUtc).Duration() <= TimeSpan.FromSeconds(2),
                $"JWT exp {tokenExpiresAt:O} does not match ExpiresAtUtc {token.ExpiresAtUtc:O}.");
            return token.AccessToken;
        }

        var registration = new { email, password, displayName = "Sam" };
        await Post("register", registration, HttpStatusCode.Accepted);
        await Post("register", registration, HttpStatusCode.Accepted);
        await Post("login", new { email, password }, HttpStatusCode.Unauthorized);
        using (var failedLoginScope = host.Services.CreateScope())
        {
            var failedLoginDb = failedLoginScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var unconfirmedUserId = await failedLoginDb.Users
                .Where(candidate => candidate.Email == email)
                .Select(candidate => candidate.Id)
                .SingleAsync();
            Assert.False(await failedLoginDb.RefreshSessions.AnyAsync(session => session.UserId == unconfirmedUserId));
        }

        await Post("resend-confirmation", new { email }, HttpStatusCode.Accepted);
        await Post("confirm-email", new { email, mail.Token }, HttpStatusCode.NoContent);
        var accessToken = await LoginForToken(password);
        await Post("forgot-password", new { email = $"{Guid.NewGuid():N}@example.com" }, HttpStatusCode.Accepted);
        await Post("forgot-password", new { email }, HttpStatusCode.Accepted);
        var reset = new { email, mail.Token, newPassword };
        await Post("reset-password", reset, HttpStatusCode.NoContent);
        await Post("reset-password", reset, HttpStatusCode.BadRequest);

        // A password reset is a security event: the token issued before the reset must stop working.
        using (var staleRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            staleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var staleResponse = await client.SendAsync(staleRequest);
            Assert.Equal(HttpStatusCode.Unauthorized, staleResponse.StatusCode);
            Assert.Equal("application/problem+json", staleResponse.Content.Headers.ContentType?.MediaType);
            using var staleDocument = JsonDocument.Parse(await staleResponse.Content.ReadAsStringAsync());
            Assert.Equal("auth.unauthorized", staleDocument.RootElement.GetProperty("code").GetString());
        }

        var freshToken = await LoginForToken(newPassword);
        for (var i = 0; i < 5; i++)
        {
            await Post("login", new { email, password }, HttpStatusCode.Unauthorized);
        }
        await Post("login", new { email, password = newPassword }, HttpStatusCode.Unauthorized);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.True(await db.Set<UserProfile>().AnyAsync(p => p.UserId == user.Id));

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", freshToken);
        using var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        Assert.Equal(user.Id, me.UserId);
        Assert.Equal("Sam", me.UserName);
        Assert.True(me.IsAuthenticated);
        Assert.Empty(me.Roles);
        Assert.Contains(me.Claims, claim => claim.Type == "email_verified" && claim.Value == "true");
    }

    private sealed class TestMail : IAccountMail
    {
        public string Token { get; private set; } = string.Empty;

        public Task SendAsync(string email, bool reset, string token, CancellationToken cancellationToken)
        {
            Token = token;
            return Task.CompletedTask;
        }
    }
}
