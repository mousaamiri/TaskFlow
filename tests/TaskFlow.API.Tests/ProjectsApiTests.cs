using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ProjectsApiTests(TaskFlowApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Session(ApplicationUser User, HttpClient Client) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private async Task<Session> CreateSessionAsync()
    {
        var user = await TestUsers.CreateAsync(factory, "ProjectManager");
        var client = await TestUsers.CreateMintedClientAsync(factory, user);
        return new Session(user, client);
    }

    private async Task RefreshTokenAsync(HttpClient client, ApplicationUser user)
    {
        var accessVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(factory, user.Id, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));
    }

    private async Task<int> CountProjectsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Projects.CountAsync();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Full_lifecycle_create_get_update_delete()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        // Create
        var createResponse = await client.PostAsJsonAsync(
            "/api/projects",
            new { name = "  Migration  ", description = "Pilot" });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await ReadJsonAsync(createResponse);
        var id = created.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, id);
        Assert.NotNull(createResponse.Headers.Location);
        Assert.Contains($"/api/projects/{id}", createResponse.Headers.Location!.ToString());

        // Creating the project also created the creator's membership, bumping the creator's access version;
        // the token used for the create is now stale, so re-mint before continuing.
        await RefreshTokenAsync(client, session.User);

        // Get by Location with ETag
        var getResponse = await client.GetAsync(createResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var etag = getResponse.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrWhiteSpace(etag));

        var fetched = await ReadJsonAsync(getResponse);
        Assert.False(fetched.TryGetProperty("rowVersion", out _));
        Assert.Equal("Migration", fetched.GetProperty("name").GetString());
        Assert.Equal("Pilot", fetched.GetProperty("description").GetString());

        // List contains the created project
        var listResponse = await client.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = await ReadJsonAsync(listResponse);
        Assert.All(list.GetProperty("items").EnumerateArray(), item => Assert.False(item.TryGetProperty("rowVersion", out _)));
        Assert.True(list.GetProperty("totalCount").GetInt32() >= 1);
        Assert.Contains(list.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == id);

        // Update with stale version is rejected and changes nothing
        var staleResponse = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "ShouldNotApply", description = (string?)null },
            ifMatch: "\"AAAA\""));
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleResponse.StatusCode);
        Assert.Equal("application/problem+json", staleResponse.Content.Headers.ContentType?.MediaType);

        // A no-op update with a stale version is still rejected
        var noOpStaleResponse = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Migration", description = "Pilot" },
            ifMatch: "\"AAAA\""));
        Assert.Equal(HttpStatusCode.PreconditionFailed, noOpStaleResponse.StatusCode);

        // Update with the current ETag succeeds
        var updateResponse = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Renamed", description = (string?)null },
            ifMatch: etag));
        Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

        // Re-read: new values and a new ETag
        var afterUpdate = await client.GetAsync($"/api/projects/{id}");
        Assert.Equal(HttpStatusCode.OK, afterUpdate.StatusCode);
        var newEtag = afterUpdate.Headers.ETag?.Tag;
        Assert.NotEqual(etag, newEtag);
        var updated = await ReadJsonAsync(afterUpdate);
        Assert.Equal("Renamed", updated.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("description").ValueKind);

        // The old ETag is now stale
        var staleAfterUpdate = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Again", description = "x" },
            ifMatch: etag));
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleAfterUpdate.StatusCode);

        // Delete requires If-Match
        var deleteWithoutVersion = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{id}"));
        Assert.Equal(HttpStatusCode.PreconditionRequired, deleteWithoutVersion.StatusCode);

        // Delete with current ETag
        var deleteResponse = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{id}", newEtag));
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Deleting the project bumps every active member's access version, including the creator.
        await RefreshTokenAsync(client, session.User);

        // Gone afterwards
        var getAfterDelete = await client.GetAsync($"/api/projects/{id}");
        Assert.Equal(HttpStatusCode.NotFound, getAfterDelete.StatusCode);

        var deleteAgain = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{id}", newEtag));
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [Fact]
    public async Task Create_with_blank_name_returns_400_problem_without_persisting()
    {
        var before = await CountProjectsAsync();
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.PostAsJsonAsync("/api/projects", new { name = "   ", description = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await ReadJsonAsync(response);
        Assert.Equal("project.name.empty", problem.GetProperty("code").GetString());
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        Assert.Equal(before, await CountProjectsAsync());
    }

    [Fact]
    public async Task Create_without_body_returns_400_problem()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/projects")
        {
            Content = new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json"),
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("request.invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Get_unknown_project_returns_404_problem()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.GetAsync($"/api/projects/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("project.not_found", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        Assert.False(problem.TryGetProperty("stackTrace", out _));
    }

    [Fact]
    public async Task Update_without_if_match_returns_428()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        var create = await client.PostAsJsonAsync("/api/projects", new { name = "NoHeader", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await ReadJsonAsync(create)).GetProperty("id").GetGuid();

        // The create bumped the creator's access version; re-mint so the 428 assertion is not masked by 401.
        await RefreshTokenAsync(client, session.User);

        var response = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Changed", description = (string?)null }));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal("project.if_match.required", (await ReadJsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task List_rejects_paging_outside_contract()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.GetAsync("/api/projects?offset=0&pageSize=101");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("paging.page_size.invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task List_rejects_negative_offset_with_400_problem()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.GetAsync("/api/projects?offset=-1&pageSize=100");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("paging.offset.invalid", problem.GetProperty("code").GetString());
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task List_accepts_maximum_offset()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.GetAsync("/api/projects?offset=2147483647&pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await ReadJsonAsync(response);
        Assert.Equal(int.MaxValue, list.GetProperty("offset").GetInt32());
        Assert.Empty(list.GetProperty("items").EnumerateArray());
    }

    private async Task<(Guid Id, string ETag)> CreateAndReadETagAsync(Session session)
    {
        var create = await session.Client.PostAsJsonAsync(
            "/api/projects",
            new { name = "For concurrency", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await ReadJsonAsync(create)).GetProperty("id").GetGuid();

        // Creating the project bumped the creator's access version; re-mint before the follow-up read.
        await RefreshTokenAsync(session.Client, session.User);

        var get = await session.Client.GetAsync($"/api/projects/{id}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        return (id, get.Headers.ETag!.Tag);
    }

    private async Task<bool> ProjectExistsAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Projects.AnyAsync(p => p.Id == id);
    }

    [Fact]
    public async Task Delete_with_stale_etag_returns_412_and_keeps_record()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        var (id, staleEtag) = await CreateAndReadETagAsync(session);

        // Change the row so the earlier ETag becomes stale.
        var update = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Newer version", description = (string?)null },
            ifMatch: staleEtag));
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);

        var delete = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{id}", staleEtag));

        Assert.Equal(HttpStatusCode.PreconditionFailed, delete.StatusCode);
        Assert.Equal("application/problem+json", delete.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(delete);
        Assert.Equal("project.version_mismatch", problem.GetProperty("code").GetString());
        Assert.Equal(412, problem.GetProperty("status").GetInt32());
        Assert.True(await ProjectExistsAsync(id));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/{id}")).StatusCode);
    }

    [Fact]
    public async Task Put_with_invalid_if_match_returns_400_problem()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        var (id, _) = await CreateAndReadETagAsync(session);

        var response = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{id}",
            new { name = "Should not apply", description = (string?)null },
            ifMatch: "not-base64!!"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("request.if_match.invalid", problem.GetProperty("code").GetString());
        var get = await client.GetAsync($"/api/projects/{id}");
        Assert.Equal("For concurrency", (await ReadJsonAsync(get)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Delete_with_invalid_if_match_returns_400_problem_and_keeps_record()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        var (id, _) = await CreateAndReadETagAsync(session);

        var response = await client.SendAsync(ProjectApiClient.Delete($"/api/projects/{id}", "%%%not-base64%%%"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("request.if_match.invalid", problem.GetProperty("code").GetString());
        Assert.True(await ProjectExistsAsync(id));
    }

    [Fact]
    public async Task Put_on_non_existing_project_returns_404_problem()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        var missingId = Guid.NewGuid();

        var response = await client.SendAsync(ProjectApiClient.PutJson(
            $"/api/projects/{missingId}",
            new { name = "Ghost", description = (string?)null },
            ifMatch: "\"AAAA\""));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadJsonAsync(response);
        Assert.Equal("project.not_found", problem.GetProperty("code").GetString());
        Assert.False(await ProjectExistsAsync(missingId));
    }

    [Fact]
    public async Task List_skips_exactly_one_record_for_offset_one()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;
        await CreateAndReadETagAsync(session);
        await CreateAndReadETagAsync(session);
        var first = await ReadJsonAsync(await client.GetAsync("/api/projects?offset=0&pageSize=2"));
        var next = await ReadJsonAsync(await client.GetAsync("/api/projects?offset=1&pageSize=2"));
        Assert.Equal(1, next.GetProperty("offset").GetInt32());
        Assert.Equal(first.GetProperty("totalCount").GetInt32(), next.GetProperty("totalCount").GetInt32());
        Assert.Equal(first.GetProperty("items")[1].GetProperty("id").GetGuid(),
            next.GetProperty("items")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task List_uses_default_page_size_of_20()
    {
        using var session = await CreateSessionAsync();
        var client = session.Client;

        var response = await client.GetAsync("/api/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await ReadJsonAsync(response);
        Assert.Equal(0, list.GetProperty("offset").GetInt32());
        Assert.False(list.TryGetProperty("page", out _));
        Assert.Equal(20, list.GetProperty("pageSize").GetInt32());
    }
}
