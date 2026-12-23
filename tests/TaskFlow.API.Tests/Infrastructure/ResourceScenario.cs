using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Rbac;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Builds the Phase 07 authorization scenario through the real API: two projects (P and Q), a manager,
/// a team leader, two employees, a local viewer, an inactive member and a non-member, plus tasks that cover
/// assigned, unassigned, completed and creator-but-not-assignee relationships.
/// </summary>
internal sealed class ResourceScenario : IAsyncDisposable
{
    private readonly TaskFlowApiFactory _factory;
    private readonly List<HttpClient> _clients = [];
    private readonly Dictionary<Guid, HttpClient> _clientsByUser = [];

    private ResourceScenario(TaskFlowApiFactory factory) => _factory = factory;

    public ApplicationUser Manager { get; private set; } = null!;
    public ApplicationUser Leader { get; private set; } = null!;
    public ApplicationUser EmployeeA { get; private set; } = null!;
    public ApplicationUser EmployeeB { get; private set; } = null!;
    public ApplicationUser Viewer { get; private set; } = null!;
    public ApplicationUser InactiveMember { get; private set; } = null!;
    public ApplicationUser NonMember { get; private set; } = null!;
    public ApplicationUser Admin { get; private set; } = null!;

    public HttpClient ManagerClient { get; private set; } = null!;
    public HttpClient LeaderClient { get; private set; } = null!;
    public HttpClient EmployeeAClient { get; private set; } = null!;
    public HttpClient EmployeeBClient { get; private set; } = null!;
    public HttpClient ViewerClient { get; private set; } = null!;
    public HttpClient InactiveMemberClient { get; private set; } = null!;
    public HttpClient NonMemberClient { get; private set; } = null!;
    public HttpClient AdminClient { get; private set; } = null!;

    public Guid ProjectP { get; private set; }
    public Guid ProjectQ { get; private set; }

    public Guid TaskA { get; private set; }
    public Guid TaskB { get; private set; }
    public Guid TaskUnassigned { get; private set; }
    public Guid TaskDone { get; private set; }
    public Guid TaskCreatedByAUnassigned { get; private set; }
    public Guid TaskCreatedByAAssignedToB { get; private set; }
    public Guid TaskQ { get; private set; }

    public static async Task<ResourceScenario> CreateAsync(TaskFlowApiFactory factory)
    {
        var scenario = new ResourceScenario(factory);
        await scenario.BuildAsync();
        return scenario;
    }

    private async Task<HttpClient> ClientForAsync(ApplicationUser user)
    {
        // Mint a real signed JWT instead of calling /api/auth/login so the auth rate limiter is not
        // exhausted by the many scenario users; the token still goes through real JWT and freshness
        // validation and is bound to the user's current persisted access version.
        var client = await TestUsers.CreateMintedClientAsync(_factory, user);
        _clients.Add(client);
        _clientsByUser[user.Id] = client;
        return client;
    }

    /// <summary>
    /// Re-mints the user's bearer token against their current persisted access version after an access
    /// change invalidated the previous token. This mirrors a fresh login without spending the shared
    /// login rate-limit budget.
    /// </summary>
    public async Task RefreshAsync(ApplicationUser user)
    {
        var client = _clientsByUser[user.Id];
        var accessVersion = await TestUsers.GetAccessVersionAsync(_factory, user.Id);
        var sessionId = await TestUsers.CreateSessionAsync(_factory, user.Id, accessVersion);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, accessVersion, sessionId));
    }

    private async Task BuildAsync()
    {
        Manager = await TestUsers.CreateAsync(_factory, RbacCatalog.ProjectManager);
        Leader = await TestUsers.CreateAsync(_factory, RbacCatalog.TeamLeader);
        EmployeeA = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        EmployeeB = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        Viewer = await TestUsers.CreateAsync(_factory, RbacCatalog.Viewer);
        InactiveMember = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        NonMember = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        Admin = await TestUsers.CreateAsync(_factory, RbacCatalog.Admin);

        ManagerClient = await ClientForAsync(Manager);
        LeaderClient = await ClientForAsync(Leader);
        EmployeeAClient = await ClientForAsync(EmployeeA);
        EmployeeBClient = await ClientForAsync(EmployeeB);
        ViewerClient = await ClientForAsync(Viewer);
        InactiveMemberClient = await ClientForAsync(InactiveMember);
        NonMemberClient = await ClientForAsync(NonMember);
        AdminClient = await ClientForAsync(Admin);

        ProjectP = await CreateProjectAsync(ManagerClient, "Project P");
        await RefreshAsync(Manager);
        ProjectQ = await CreateProjectAsync(ManagerClient, "Project Q");
        await RefreshAsync(Manager);

        await AddMemberAsync(ManagerClient, ProjectP, Leader.Id, RbacCatalog.TeamLeader);
        await AddMemberAsync(ManagerClient, ProjectP, EmployeeA.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP, EmployeeB.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP, Viewer.Id, RbacCatalog.Viewer);
        await AddMemberAsync(ManagerClient, ProjectP, InactiveMember.Id, RbacCatalog.Employee);

        var inactiveEtag = await GetMemberEtagAsync(ManagerClient, ProjectP, InactiveMember.Id);
        using (var response = await ManagerClient.SendAsync(
            ProjectApiClient.Delete($"/api/projects/{ProjectP}/members/{InactiveMember.Id}", inactiveEtag)))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        // Membership changes bumped the affected members' access versions; refresh their tokens.
        await RefreshAsync(Leader);
        await RefreshAsync(EmployeeA);
        await RefreshAsync(EmployeeB);
        await RefreshAsync(Viewer);
        await RefreshAsync(InactiveMember);

        TaskA = await CreateTaskAsync(ManagerClient, ProjectP, "Task A", EmployeeA.Id);
        TaskB = await CreateTaskAsync(ManagerClient, ProjectP, "Task B", EmployeeB.Id);
        TaskUnassigned = await CreateTaskAsync(ManagerClient, ProjectP, "Unassigned task", null);
        TaskDone = await CreateTaskAsync(ManagerClient, ProjectP, "Completed task", EmployeeB.Id);

        await TransitionAsync(ManagerClient, ProjectP, TaskDone, "InProgress");
        await TransitionAsync(ManagerClient, ProjectP, TaskDone, "Done");

        TaskCreatedByAUnassigned = await SeedTaskAsync(ProjectP, "Created by A, unassigned", EmployeeA.Id, null);
        TaskCreatedByAAssignedToB = await SeedTaskAsync(
            ProjectP,
            "Created by A, assigned to B",
            EmployeeA.Id,
            EmployeeB.Id);

        TaskQ = await CreateTaskAsync(ManagerClient, ProjectQ, "Task in Q", null);
    }

    public async Task<Guid> CreateProjectAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/projects",
            new { name, description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await RbacApi.JsonAsync(response)).GetProperty("id").GetGuid();
    }

    public async Task AddMemberAsync(HttpClient managerClient, Guid projectId, Guid userId, string responsibility)
    {
        using var response = await managerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/members",
            new { userId, responsibility });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public async Task<string> GetMemberEtagAsync(HttpClient client, Guid projectId, Guid userId)
    {
        using var response = await client.GetAsync($"/api/projects/{projectId}/members?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await RbacApi.JsonAsync(response);
        var member = json.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("userId").GetGuid() == userId);
        return member.GetProperty("etag").GetString()!;
    }

    public async Task<Guid> CreateTaskAsync(HttpClient client, Guid projectId, string title, Guid? assigneeId)
    {
        using var response = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/tasks",
            new { title, description = (string?)null, assigneeId, dueAtUtc = (DateTimeOffset?)null });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await RbacApi.JsonAsync(response)).GetProperty("id").GetGuid();
    }

    public async Task<(JsonElement Json, string ETag)> GetTaskAsync(
        HttpClient client,
        Guid projectId,
        Guid taskId)
    {
        using var response = await client.GetAsync($"/api/projects/{projectId}/tasks/{taskId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var etag = response.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
        return (await RbacApi.JsonAsync(response), etag);
    }

    public async Task TransitionAsync(HttpClient client, Guid projectId, Guid taskId, string status)
    {
        var etag = await GetTaskEtagAsync(client, projectId, taskId);
        using var response = await client.SendAsync(PutJson(
            $"/api/projects/{projectId}/tasks/{taskId}/status",
            new { status },
            etag));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<string> GetTaskEtagAsync(HttpClient client, Guid projectId, Guid taskId)
    {
        var (_, etag) = await GetTaskAsync(client, projectId, taskId);
        return etag;
    }

    public async Task<Guid> SeedTaskAsync(
        Guid projectId,
        string title,
        Guid createdBy,
        Guid? assigneeId,
        TaskItemStatus status = TaskItemStatus.Todo)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var task = TaskItem.Create(
            Guid.NewGuid(),
            projectId,
            title,
            null,
            createdBy,
            assigneeId,
            null,
            DateTimeOffset.UtcNow);
        if (status is TaskItemStatus.InProgress or TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.InProgress, DateTimeOffset.UtcNow);
        }

        if (status == TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.Done, DateTimeOffset.UtcNow);
        }

        db.TaskItems.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    }

    public async Task GrantAsync(Guid userId, string permissionCode)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var accessVersions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
        var now = DateTimeOffset.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.UserPermissions.Add(UserPermission.Create(
            Guid.NewGuid(),
            userId,
            RbacApi.PermissionId(permissionCode),
            Guid.NewGuid(),
            "Phase 07 test grant",
            now.AddMinutes(-5),
            now.AddHours(1)));
        await db.SaveChangesAsync();
        // Model production: granting a permission bumps the target's access version, invalidating old tokens.
        await accessVersions.IncrementAsync(userId, CancellationToken.None);
        await transaction.CommitAsync();
    }

    public async Task<TaskSnapshot?> ReadTaskAsync(Guid taskId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.TaskItems.AsNoTracking()
            .Where(task => task.Id == taskId)
            .Select(task => new TaskSnapshot(
                task.Title,
                task.Status,
                task.AssigneeId,
                task.CreatedBy,
                task.RowVersion))
            .SingleOrDefaultAsync();
    }

    public async Task<MemberSnapshot?> ReadMemberAsync(Guid projectId, Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId && member.UserId == userId)
            .Select(member => new MemberSnapshot(
                member.Responsibility,
                member.IsActive,
                member.RowVersion))
            .SingleOrDefaultAsync();
    }

    public async Task<int> CountTasksAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.TaskItems.CountAsync(task => task.ProjectId == projectId);
    }

    public async Task<bool> ProjectExistsAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Projects.AnyAsync(project => project.Id == projectId);
    }

    public static HttpRequestMessage PutJson(string url, object body, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = JsonContent.Create(body),
        };

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    public static HttpRequestMessage PostJson(string url, object body, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body),
        };

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    public ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}

internal sealed record TaskSnapshot(
    string Title,
    TaskItemStatus Status,
    Guid? AssigneeId,
    Guid CreatedBy,
    byte[] RowVersion);

internal sealed record MemberSnapshot(
    TaskFlow.Domain.Projects.ProjectResponsibility Responsibility,
    bool IsActive,
    byte[] RowVersion);
