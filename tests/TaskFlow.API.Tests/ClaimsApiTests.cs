using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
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
public sealed class ClaimsApiTests(TaskFlowApiFactory factory)
{
    private const string Password = "Test-Password1!";

    private async Task<ApplicationUser> CreateConfirmedUserAsync(string? displayName = null)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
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
        if (displayName is not null)
        {
            db.Add(UserProfile.Create(user.Id, displayName, null));
            await db.SaveChangesAsync();
        }

        return user;
    }

    private static async Task<string> LoginAsync(HttpClient client, ApplicationUser user)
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
        Assert.Equal("Bearer", token.TokenType);
        return token.AccessToken;
    }

    private static async Task<MeResponse> GetMeAsync(HttpClient client, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotNull(me);
        return me;
    }

    private static string[] ClaimValues(JsonWebToken jwt, string type) =>
        jwt.Claims.Where(claim => claim.Type == type).Select(claim => claim.Value).ToArray();

    [Fact]
    public async Task Login_issues_approved_user_role_and_custom_claims_and_me_returns_them()
    {
        var user = await CreateConfirmedUserAsync("Demo User");
        var roleName = $"ClaimsRole-{Guid.NewGuid():N}";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var managed = await users.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(managed);
            var role = new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = roleName };
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            Assert.True((await roles.AddClaimAsync(role, new Claim("organizational_scope", "Internal"))).Succeeded);
            Assert.True((await users.AddClaimAsync(managed, new Claim("department", "Engineering"))).Succeeded);
            Assert.True((await users.AddToRoleAsync(managed, roleName)).Succeeded);
        }

        using var client = factory.CreateClient();
        var accessToken = await LoginAsync(client, user);
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken);

        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal(["Demo User"], ClaimValues(jwt, "name"));
        Assert.Equal(["true"], ClaimValues(jwt, "email_verified"));
        Assert.Equal(["Engineering"], ClaimValues(jwt, "department"));
        Assert.Equal(["Internal"], ClaimValues(jwt, "organizational_scope"));
        Assert.Equal([roleName], ClaimValues(jwt, "role"));

        var me = await GetMeAsync(client, accessToken);

        Assert.Equal(user.Id, me.UserId);
        Assert.Equal("Demo User", me.UserName);
        Assert.True(me.IsAuthenticated);
        Assert.Equal([roleName], me.Roles);
        Assert.Contains(me.Claims, claim => claim.Type == "department" && claim.Value == "Engineering");
        Assert.Contains(me.Claims, claim => claim.Type == "organizational_scope" && claim.Value == "Internal");
        Assert.Contains(me.Claims, claim => claim.Type == "email_verified" && claim.Value == "true");
        Assert.DoesNotContain(me.Claims, claim => claim.Type is "name" or "role" or "sub" or "jti");
    }

    [Fact]
    public async Task User_without_roles_or_optional_claims_gets_200_and_sensitive_claims_are_not_exposed()
    {
        var user = await CreateConfirmedUserAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var managed = await users.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(managed);
            Assert.True((await users.AddClaimAsync(managed, new Claim("security_stamp", "should-not-leak"))).Succeeded);
            Assert.True((await users.AddClaimAsync(managed, new Claim("email", "user@example.com"))).Succeeded);
        }

        using var client = factory.CreateClient();
        var accessToken = await LoginAsync(client, user);
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken);

        Assert.Empty(ClaimValues(jwt, "role"));
        Assert.Empty(ClaimValues(jwt, "name"));
        Assert.Empty(ClaimValues(jwt, "department"));
        Assert.Empty(ClaimValues(jwt, "security_stamp"));
        Assert.Empty(ClaimValues(jwt, "email"));

        var me = await GetMeAsync(client, accessToken);

        Assert.Equal(user.Id, me.UserId);
        Assert.Null(me.UserName);
        Assert.Empty(me.Roles);
        Assert.Equal(["email_verified"], me.Claims.Select(claim => claim.Type).ToArray());
        Assert.DoesNotContain(me.Claims, claim => claim.Type is "security_stamp" or "email");
    }

    [Fact]
    public async Task Registration_does_not_accept_injected_claims_or_roles()
    {
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices((_, services) => services.AddSingleton<IAccountMail>(new NoopMail())));
        using var client = host.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";

        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = Password,
            displayName = "Injector",
            department = "Engineering",
            roles = new[] { "SuperAdmin" },
            claims = new[] { new { type = "department", value = "Engineering" } },
        });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await db.Users.SingleAsync(candidate => candidate.Email == email);

        Assert.Empty(await db.UserClaims.Where(claim => claim.UserId == user.Id).ToListAsync());
        Assert.Empty(await db.UserRoles.Where(role => role.UserId == user.Id).ToListAsync());

        user.EmailConfirmed = true;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        var accessToken = await LoginAsync(client, user);
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(accessToken);
        Assert.Empty(ClaimValues(jwt, "role"));
        Assert.Empty(ClaimValues(jwt, "department"));
    }

    [Fact]
    public async Task Updated_claims_and_role_removal_are_reflected_in_new_tokens_only()
    {
        var user = await CreateConfirmedUserAsync("Demo User");
        var roleName = $"ClaimsRole-{Guid.NewGuid():N}";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var managed = await users.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(managed);
            var role = new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = roleName };
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            Assert.True((await roles.AddClaimAsync(role, new Claim("organizational_scope", "Internal"))).Succeeded);
            Assert.True((await users.AddClaimAsync(managed, new Claim("department", "Engineering"))).Succeeded);
            Assert.True((await users.AddToRoleAsync(managed, roleName)).Succeeded);
        }

        using var client = factory.CreateClient();
        var firstToken = await LoginAsync(client, user);
        var firstJwt = new JsonWebTokenHandler().ReadJsonWebToken(firstToken);
        Assert.Equal(["Engineering"], ClaimValues(firstJwt, "department"));
        Assert.Equal(["Internal"], ClaimValues(firstJwt, "organizational_scope"));
        Assert.Equal([roleName], ClaimValues(firstJwt, "role"));

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var managed = await users.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(managed);
            Assert.True((await users.ReplaceClaimAsync(
                managed,
                new Claim("department", "Engineering"),
                new Claim("department", "Product"))).Succeeded);
            Assert.True((await users.AddClaimAsync(managed, new Claim("employee_code", "EMP-1"))).Succeeded);
            Assert.True((await users.RemoveClaimAsync(managed, new Claim("employee_code", "EMP-1"))).Succeeded);
            Assert.True((await users.RemoveFromRoleAsync(managed, roleName)).Succeeded);
        }

        var secondToken = await LoginAsync(client, user);
        var secondJwt = new JsonWebTokenHandler().ReadJsonWebToken(secondToken);
        Assert.Equal(["Product"], ClaimValues(secondJwt, "department"));
        Assert.Empty(ClaimValues(secondJwt, "organizational_scope"));
        Assert.Empty(ClaimValues(secondJwt, "role"));
        Assert.Empty(ClaimValues(secondJwt, "employee_code"));

        // The first token is an issuance-time snapshot and keeps the old value.
        Assert.Equal(["Engineering"], ClaimValues(new JsonWebTokenHandler().ReadJsonWebToken(firstToken), "department"));
    }

    [Fact]
    public async Task Identity_claim_operations_surface_identity_result_failures()
    {
        var first = await CreateConfirmedUserAsync();
        var second = await CreateConfirmedUserAsync();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var managed = await users.FindByIdAsync(first.Id.ToString());
        Assert.NotNull(managed);
        managed.Email = second.Email;
        managed.UserName = second.UserName;

        var result = await users.AddClaimAsync(managed, new Claim("department", "Engineering"));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Code == "DuplicateEmail");
    }

    private sealed class NoopMail : IAccountMail
    {
        public Task SendAsync(string email, bool reset, string token, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
