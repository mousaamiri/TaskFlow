using System.Net;
using System.Net.Http.Json;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Mandatory second-factor policy per the approved architecture: Admin and SuperAdmin are mandatory, other
/// roles (including ProjectManager) are optional, and a mandatory account may not switch the factor off.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10AdminPolicyApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Administrator_cannot_disable_mandatory_two_factor()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = await TestUsers.CreateClientForUserAsync(factory, admin);

        using var response = await client.PostAsJsonAsync(
            "/api/auth/2fa/disable",
            new { password = TestUsers.Password, code = "000000" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, admin.Id));
    }

    [Fact]
    public async Task Existing_administrator_without_a_factor_is_restricted_to_enrollment()
    {
        var admin = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);

        var login = await Phase10Api.LoginAsync(client, admin.Email!, TestUsers.Password);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("requiresEnrollment", login.ChallengeStatus);
        Assert.Null(login.AccessToken);
        Assert.Null(login.RefreshCookie);
        Assert.NotNull(login.ChallengeToken);

        // The restricted challenge is not a session and cannot be used as an access token.
        using var restricted = await Phase10Api.GetWithBearerAsync(factory, "/api/me", login.ChallengeToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, restricted.StatusCode);
    }

    [Fact]
    public async Task Project_manager_is_not_required_to_have_a_second_factor()
    {
        var manager = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.ProjectManager);
        using var client = Phase10Api.NewClient(factory);

        var login = await Phase10Api.LoginAsync(client, manager.Email!, TestUsers.Password);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("authenticated", login.ChallengeStatus);
        Assert.NotNull(login.AccessToken);
        Assert.NotNull(login.RefreshCookie);
    }
}
