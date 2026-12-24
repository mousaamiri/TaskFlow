using System.Net;
using System.Net.Http.Json;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Security state transition evidence: enabling an optional second factor rotates the security stamp and
/// access version and revokes the previously issued session, so an old access token and refresh token stop
/// working while the security stamp alone never silently invalidated a JWT elsewhere.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10SecurityStateTransitionTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Enabling_a_second_factor_rotates_access_version_and_revokes_the_previous_session()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var client = Phase10Api.NewClient(factory);
        var session = await AuthTestDriver.LoginAsync(client, user);
        var versionBefore = await TestUsers.GetAccessVersionAsync(factory, user.Id);

        using (var setup = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/setup",
            new { password = TestUsers.Password },
            bearer: session.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
            var provisioning = await setup.Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Phase10Api.Json);
            Assert.NotNull(provisioning);
            var code = TotpHelper.Compute(provisioning!.SharedKey, DateTimeOffset.UtcNow);

            using var confirm = await Phase10Api.PostJsonAsync(
                client,
                "/api/auth/2fa/confirm",
                new { password = TestUsers.Password, code },
                bearer: session.AccessToken);
            Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        }

        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, user.Id));
        Assert.True(
            await TestUsers.GetAccessVersionAsync(factory, user.Id) > versionBefore,
            "Enabling a second factor must bump the access version.");

        using var stale = await Phase10Api.GetWithBearerAsync(factory, "/api/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);

        var (refreshStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            factory, session.RefreshToken, session.CsrfCookie, session.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshStatus);
    }
}
