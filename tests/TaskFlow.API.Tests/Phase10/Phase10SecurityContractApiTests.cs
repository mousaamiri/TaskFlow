using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// HTTP-level contract coverage for the Phase 10 error codes and cookie behaviours that the concurrency and
/// challenge suites do not assert: already-enabled, mandatory, self-operation, not-found, CSRF rejection,
/// no-store caching, CSRF cookie flags and recovery-code regeneration invalidation.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10SecurityContractApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Anonymous_enrollment_endpoints_require_csrf()
    {
        using var client = Phase10Api.NewClient(factory);
        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/enroll/begin",
            new { challengeToken = "unknown-challenge", recoveryAuthorization = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("auth.csrf_invalid", await Phase10Api.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Privileged_login_and_enrollment_responses_are_not_cacheable()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        using var login = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/login",
            new { email = admin.Email, password = TestUsers.Password },
            csrfToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("no-store", login.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);

        var enrollmentUser = await TestUsers.CreateWithoutTwoFactorAsync(factory, RbacCatalog.Admin);
        using var enrollmentClient = Phase10Api.NewClient(factory);
        var (enrollmentCsrf, _) = await Phase10Api.CsrfAsync(enrollmentClient);
        var enrollmentLogin = await Phase10Api.LoginAsync(enrollmentClient, enrollmentUser.Email!, TestUsers.Password);
        Assert.Equal("requiresEnrollment", enrollmentLogin.ChallengeStatus);
        using var begin = await Phase10Api.PostJsonAsync(
            enrollmentClient,
            "/api/auth/2fa/enroll/begin",
            new { challengeToken = enrollmentLogin.ChallengeToken, recoveryAuthorization = (string?)null },
            enrollmentCsrf);
        Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        Assert.Contains("no-store", begin.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Csrf_cookie_is_secure_http_only_and_same_site_lax()
    {
        using var client = Phase10Api.NewClient(factory);
        using var response = await client.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"{AuthTestDriver.CsrfCookieName}=", header, StringComparison.Ordinal);
        // Inspect the cookie attributes after the first ';' so the cookie *name* (__Secure-tf_csrf) cannot
        // satisfy the Secure-attribute assertion by itself.
        var attributes = header.Split(';').Skip(1).Select(attribute => attribute.Trim()).ToArray();
        Assert.Contains(attributes, attribute => attribute.Equals("secure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("samesite=lax", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(attributes, attribute => attribute.Equals("path=/api/auth", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Setup_on_an_account_that_already_has_a_factor_returns_already_enabled()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var bearer = await SignInAsync(admin);
        using var client = CreateBearerClient(bearer);
        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/setup",
            new { password = TestUsers.Password },
            bearer: bearer);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("twofactor.already_enabled", await Phase10Api.ProblemCodeAsync(response));
    }

    [Theory]
    [InlineData(RbacCatalog.Admin)]
    [InlineData(RbacCatalog.SuperAdmin)]
    public async Task Mandatory_two_factor_cannot_be_disabled_by_a_privileged_account(string role)
    {
        var user = await TestUsers.CreateAsync(factory, role);
        var bearer = await SignInAsync(user);
        using var client = CreateBearerClient(bearer);
        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/disable",
            new { password = TestUsers.Password, code = "000000" },
            bearer: bearer);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("twofactor.mandatory", await Phase10Api.ProblemCodeAsync(response));
        Assert.True(await Phase10Api.TwoFactorEnabledAsync(factory, user.Id));
    }

    [Fact]
    public async Task Self_deactivation_and_self_reactivation_are_refused_with_stable_codes()
    {
        var actor = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = CreateBearerClient(await SignInAsync(actor));

        using var deactivate = await client.PostAsync($"/api/admin/users/{actor.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);
        Assert.Equal("account.self_deactivation", await Phase10Api.ProblemCodeAsync(deactivate));

        using var reactivate = await client.PostAsync($"/api/admin/users/{actor.Id}/reactivate", null);
        Assert.Equal(HttpStatusCode.Forbidden, reactivate.StatusCode);
        Assert.Equal("account.self_operation", await Phase10Api.ProblemCodeAsync(reactivate));
        Assert.True(await Phase10Api.QueryAsync(factory, db => db.Users.AsNoTracking()
            .Where(user => user.Id == actor.Id)
            .Select(user => user.IsActive)
            .SingleAsync()));

        // A refused privileged operation is a security event in its own right.
        var audits = await Phase10Api.AuditForAsync(factory, actor.Id.ToString());
        Assert.Contains(audits, log =>
            log.Action == AuditActions.SensitiveDenial
            && log.Outcome == AuditOutcomes.Denied
            && log.ActorId == actor.Id);
    }

    [Fact]
    public async Task Deactivating_an_unknown_user_returns_user_not_found()
    {
        var actor = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        using var client = CreateBearerClient(await SignInAsync(actor));

        using var response = await client.PostAsync($"/api/admin/users/{Guid.NewGuid()}/deactivate", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("user.not_found", await Phase10Api.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Regenerating_recovery_codes_invalidates_the_previous_set()
    {
        var admin = await TestUsers.CreateAsync(factory, RbacCatalog.Admin);
        var previousCodes = await GenerateRecoveryCodesAsync(admin.Id);
        using var client = CreateBearerClient(await SignInAsync(admin));
        using var response = await Phase10Api.PostJsonAsync(
            client,
            "/api/auth/2fa/recovery-codes/regenerate",
            new { password = TestUsers.Password },
            bearer: client.DefaultRequestHeaders.Authorization!.Parameter);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var regenerated = await response.Content.ReadFromJsonAsync<RecoveryCodesResponse>(Phase10Api.Json);
        Assert.NotNull(regenerated);
        Assert.Equal(10, regenerated.RecoveryCodes.Count);
        Assert.DoesNotContain(previousCodes, code => regenerated.RecoveryCodes.Contains(code, StringComparer.Ordinal));

        // The replaced set must be dead and the fresh set must still authenticate a challenge.
        var withPrevious = await CompleteWithRecoveryCodeAsync(admin, previousCodes[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, withPrevious.Status);
        var withFresh = await CompleteWithRecoveryCodeAsync(admin, regenerated.RecoveryCodes[0]);
        Assert.Equal(HttpStatusCode.OK, withFresh.Status);
        Assert.False(string.IsNullOrWhiteSpace(withFresh.AccessToken));
    }

    private HttpClient CreateBearerClient(string bearer)
    {
        var client = Phase10Api.NewClient(factory, handleCookies: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return client;
    }

    private async Task<string> SignInAsync(ApplicationUser user)
    {
        var key = await Phase10Api.AuthenticatorKeyAsync(factory, user.Id);
        Assert.False(string.IsNullOrWhiteSpace(key));
        using var client = Phase10Api.NewClient(factory);
        return await Phase10Api.LoginWithTotpAsync(client, user.Email!, TestUsers.Password, key!);
    }

    private async Task<string[]> GenerateRecoveryCodesAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var managed = await users.FindByIdAsync(userId.ToString());
        Assert.NotNull(managed);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(managed!, 10);
        Assert.NotNull(codes);
        return codes!.ToArray();
    }

    private async Task<Phase10Login> CompleteWithRecoveryCodeAsync(ApplicationUser user, string recoveryCode)
    {
        using var client = Phase10Api.NewClient(factory);
        var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
        var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
        Assert.Equal("requiresTwoFactor", login.ChallengeStatus);
        return await Phase10Api.CompleteLoginAsync(client, login.ChallengeToken!, recoveryCode, csrfToken);
    }
}
