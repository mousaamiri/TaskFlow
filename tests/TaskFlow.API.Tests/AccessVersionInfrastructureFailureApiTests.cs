using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class AccessVersionInfrastructureFailureApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Access_state_reader_failure_returns_500_without_leaking_details()
    {
        var user = await TestUsers.CreateAsync(factory);
        var version = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, version);
        var token = JwtTestTokens.CreateValid(user.Id, version, sessionId);
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccessStateReader>();
                services.AddScoped<IAccessStateReader, ThrowingAccessStateReader>();
            }));
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Simulated database failure", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", body, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("server.error", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unauthenticated_and_invalid_token_requests_still_fail_as_401_when_reader_is_broken()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccessStateReader>();
                services.AddScoped<IAccessStateReader, ThrowingAccessStateReader>();
            }));
        using var client = host.CreateClient();

        using (var anonymous = await client.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using var invalidRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        invalidRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateWithoutAccessVersion(user.Id));
        using var invalid = await client.SendAsync(invalidRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
    }

    private sealed class ThrowingAccessStateReader : IAccessStateReader
    {
        public Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated database failure.");

        public Task<UserSessionAccessState?> GetWithSessionAsync(
            Guid userId,
            Guid sessionId,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated database failure.");
    }
}
