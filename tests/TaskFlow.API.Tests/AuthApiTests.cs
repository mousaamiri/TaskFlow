using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[CollectionDefinition("Auth SQL", DisableParallelization = true)]
public sealed class AuthSqlCollection { }

[Collection("Auth SQL")]
public sealed class AuthApiTests(TaskFlowApiFactory factory) : IClassFixture<TaskFlowApiFactory>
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
        async Task Post(string path, object body, HttpStatusCode expected)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/" + path, body);
            Assert.Equal(expected, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }

        var registration = new { email, password, displayName = "Sam" };
        await Post("register", registration, HttpStatusCode.Accepted);
        await Post("register", registration, HttpStatusCode.Accepted);
        await Post("login", new { email, password }, HttpStatusCode.Unauthorized);
        await Post("resend-confirmation", new { email }, HttpStatusCode.Accepted);
        await Post("confirm-email", new { email, mail.Token }, HttpStatusCode.NoContent);
        await Post("login", new { email, password }, HttpStatusCode.NoContent);
        await Post("forgot-password", new { email = $"{Guid.NewGuid():N}@example.com" }, HttpStatusCode.Accepted);
        await Post("forgot-password", new { email }, HttpStatusCode.Accepted);
        var reset = new { email, mail.Token, newPassword };
        await Post("reset-password", reset, HttpStatusCode.NoContent);
        await Post("reset-password", reset, HttpStatusCode.BadRequest);
        await Post("login", new { email, password = newPassword }, HttpStatusCode.NoContent);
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
