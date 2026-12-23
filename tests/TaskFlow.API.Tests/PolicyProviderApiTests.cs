using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Authorization;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class PolicyProviderApiTests(TaskFlowApiFactory factory)
{
    private static ClaimsPrincipal AuthenticatedPrincipal()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())],
            authenticationType: "Test");
        return new ClaimsPrincipal(identity);
    }

    private IAuthorizationPolicyProvider Provider =>
        factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

    [Fact]
    public void Provider_is_registered_as_a_singleton()
    {
        using var scopeA = factory.Services.CreateScope();
        using var scopeB = factory.Services.CreateScope();

        var first = scopeA.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        var second = scopeB.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.Same(first, second);
        Assert.IsType<PermissionPolicyProvider>(first);
    }

    [Fact]
    public async Task Valid_permission_policy_requires_an_authenticated_user_and_the_canonical_requirement()
    {
        var policy = await Provider.GetPolicyAsync(PermissionPolicyNames.TasksUpdate);

        Assert.NotNull(policy);
        Assert.Contains(policy!.Requirements, requirement => requirement is DenyAnonymousAuthorizationRequirement);
        var permission = Assert.Single(policy.Requirements.OfType<PermissionRequirement>());
        Assert.Equal(PermissionCodes.TasksUpdate, permission.PermissionCode);
        Assert.Same(policy, await Provider.GetPolicyAsync(PermissionPolicyNames.TasksUpdate));
    }

    [Theory]
    [InlineData("Permission:")]
    [InlineData("Permission:Unknown.Code")]
    [InlineData("Permission:tasks.update")]
    [InlineData("Permission: Tasks.Update")]
    [InlineData("Permission:Tasks.Update ")]
    [InlineData("Permission:Tasks.Update:Extra")]
    public async Task Malformed_unknown_or_non_canonical_permission_policy_fails_closed_without_a_permission_requirement(
        string policyName)
    {
        var policy = await Provider.GetPolicyAsync(policyName);

        Assert.NotNull(policy);
        Assert.Empty(policy!.Requirements.OfType<PermissionRequirement>());
        var assertion = Assert.Single(policy.Requirements.OfType<AssertionRequirement>());
        var context = new AuthorizationHandlerContext(policy.Requirements, AuthenticatedPrincipal(), resource: null);
        Assert.False(await assertion.Handler(context));
    }

    [Fact]
    public async Task Policy_outside_the_reserved_prefix_is_delegated_to_the_standard_provider()
    {
        Assert.Null(await Provider.GetPolicyAsync("SomeUnregisteredPolicy"));
        Assert.Null(await Provider.GetPolicyAsync("Default"));
        Assert.Null(await Provider.GetPolicyAsync("Fallback"));
    }

    [Fact]
    public async Task Default_policy_requires_authentication_and_fallback_is_not_configured()
    {
        var defaultPolicy = await Provider.GetDefaultPolicyAsync();
        Assert.Contains(defaultPolicy.Requirements, requirement => requirement is DenyAnonymousAuthorizationRequirement);
        Assert.Null(await Provider.GetFallbackPolicyAsync());
    }

    [Fact]
    public async Task Public_auth_route_is_reachable_while_protected_routes_require_a_token()
    {
        using var client = factory.CreateClient();

        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<TaskFlow.API.Contracts.CsrfTokenResponse>();
        Assert.NotNull(csrf);
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = "nobody@example.com", password = "x" }),
        };
        loginRequest.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        using var login = await client.SendAsync(loginRequest);
        // Reaching the login use case proves the route is not blocked by an authorization policy. Invalid
        // credentials still produce a 401, but as a ProblemDetails business response, not an empty challenge.
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal("application/problem+json", login.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/projects/{Guid.NewGuid()}/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/projects/{Guid.NewGuid()}/members")).StatusCode);
    }

    [Fact]
    public async Task Authenticated_user_without_the_permission_is_forbidden_by_the_dynamic_policy()
    {
        var user = await RbacApi.CreateUserAsync(factory);
        using var client = await TestUsers.CreateMintedClientAsync(factory, user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/projects/{Guid.NewGuid()}/tasks")).StatusCode);
    }
}
