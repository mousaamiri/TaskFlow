using System.Net;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Security audit acceptance: a successful password login and a failed password login are recorded with the
/// fixed vocabulary, correct outcome and the account id as the resource, and never carry credentials.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10AuditApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Successful_and_failed_login_are_audited_without_credentials()
    {
        var user = await TestUsers.CreateAsync(factory);

        using (var client = Phase10Api.NewClient(factory))
        {
            var login = await Phase10Api.LoginAsync(client, user.Email!, TestUsers.Password);
            Assert.Equal(HttpStatusCode.OK, login.Status);
            Assert.Equal("authenticated", login.ChallengeStatus);
        }

        using (var client = Phase10Api.NewClient(factory))
        {
            var (csrfToken, _) = await Phase10Api.CsrfAsync(client);
            using var response = await Phase10Api.PostJsonAsync(
                client,
                "/api/auth/login",
                new { email = user.Email, password = "not-the-real-password" },
                csrfToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var audit = await Phase10Api.AuditForAsync(factory, user.Id.ToString());

        Assert.Contains(
            audit,
            row => row.Action == AuditActions.LoginSucceeded && row.Outcome == AuditOutcomes.Success);
        Assert.Contains(
            audit,
            row => row.Action == AuditActions.LoginFailed && row.Outcome == AuditOutcomes.Failure);

        Assert.All(audit, row =>
        {
            Assert.DoesNotContain(TestUsers.Password, row.Action, StringComparison.Ordinal);
            Assert.DoesNotContain(TestUsers.Password, row.ResourceType, StringComparison.Ordinal);
            Assert.DoesNotContain(user.Email!, row.Action, StringComparison.Ordinal);
            Assert.DoesNotContain(user.Email!, row.ResourceType, StringComparison.Ordinal);
        });
    }
}
