using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Audit;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Rbac;
using TaskFlow.Domain.Tasks;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests.Phase11;

/// <summary>
/// Shared Phase 11 scenario built through the real API: three projects owned by one manager, local memberships
/// with distinct responsibilities, and seven P1 tasks seeded with explicit, interleaved <c>CreatedAtUtc</c>
/// values so list ordering (CreatedAtUtc descending, then Id ascending) is deterministic. Three tasks are
/// assigned to EmployeeA and four are hidden from them (assigned to a colleague or unassigned).
/// </summary>
internal sealed class Phase11Scenario : IAsyncDisposable
{
    private readonly TaskFlowApiFactory _factory;
    private readonly List<HttpClient> _clients = [];
    private readonly Dictionary<Guid, HttpClient> _clientsByUser = [];

    private Phase11Scenario(TaskFlowApiFactory factory) => _factory = factory;

    public ApplicationUser Manager { get; private set; } = null!;
    public ApplicationUser Leader { get; private set; } = null!;
    public ApplicationUser EmployeeA { get; private set; } = null!;
    public ApplicationUser Colleague { get; private set; } = null!;
    public ApplicationUser Viewer { get; private set; } = null!;
    public ApplicationUser Admin { get; private set; } = null!;
    public ApplicationUser NonMember { get; private set; } = null!;
    public ApplicationUser NoRole { get; private set; } = null!;
    public ApplicationUser EmployeeB { get; private set; } = null!;
    public ApplicationUser P2OnlyMember { get; private set; } = null!;

    public HttpClient ManagerClient { get; private set; } = null!;
    public HttpClient LeaderClient { get; private set; } = null!;
    public HttpClient EmployeeAClient { get; private set; } = null!;
    public HttpClient ColleagueClient { get; private set; } = null!;
    public HttpClient ViewerClient { get; private set; } = null!;
    public HttpClient AdminClient { get; private set; } = null!;
    public HttpClient NonMemberClient { get; private set; } = null!;
    public HttpClient NoRoleClient { get; private set; } = null!;
    public HttpClient EmployeeBClient { get; private set; } = null!;
    public HttpClient P2OnlyMemberClient { get; private set; } = null!;

    public Guid ProjectP1 { get; private set; }
    public Guid ProjectP2 { get; private set; }
    public Guid ProjectP3 { get; private set; }

    public Guid VisibleTask1 { get; private set; }
    public Guid VisibleTask2 { get; private set; }
    public Guid VisibleTask3 { get; private set; }
    public Guid HiddenTaskAssigned1 { get; private set; }
    public Guid HiddenTaskUnassigned1 { get; private set; }
    public Guid HiddenTaskAssigned2 { get; private set; }
    public Guid HiddenTaskUnassigned2 { get; private set; }

    /// <summary>All seven P1 tasks in the reader's deterministic order (CreatedAtUtc descending).</summary>
    public IReadOnlyList<Guid> AllProjectP1TaskIds { get; private set; } = [];

    public static async Task<Phase11Scenario> CreateAsync(TaskFlowApiFactory factory)
    {
        var scenario = new Phase11Scenario(factory);
        await scenario.BuildAsync();
        return scenario;
    }

    private async Task<HttpClient> ClientForAsync(ApplicationUser user)
    {
        var client = await TestUsers.CreateMintedClientAsync(_factory, user);
        _clients.Add(client);
        _clientsByUser[user.Id] = client;
        return client;
    }

    /// <summary>
    /// Re-mints the user's bearer token against their current persisted access version after an access change
    /// (membership add, role change, grant) invalidated the previous token.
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
        Colleague = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        Viewer = await TestUsers.CreateAsync(_factory, RbacCatalog.Viewer);
        Admin = await TestUsers.CreateAsync(_factory, RbacCatalog.Admin);
        NonMember = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        NoRole = await TestUsers.CreateAsync(_factory);
        EmployeeB = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);
        P2OnlyMember = await TestUsers.CreateAsync(_factory, RbacCatalog.Employee);

        ManagerClient = await ClientForAsync(Manager);
        LeaderClient = await ClientForAsync(Leader);
        EmployeeAClient = await ClientForAsync(EmployeeA);
        ColleagueClient = await ClientForAsync(Colleague);
        ViewerClient = await ClientForAsync(Viewer);
        AdminClient = await ClientForAsync(Admin);
        NonMemberClient = await ClientForAsync(NonMember);
        NoRoleClient = await ClientForAsync(NoRole);
        EmployeeBClient = await ClientForAsync(EmployeeB);
        P2OnlyMemberClient = await ClientForAsync(P2OnlyMember);

        ProjectP1 = await CreateProjectAsync(ManagerClient, "Phase11 Project P1", "Phase11 shared description");
        await RefreshAsync(Manager);
        ProjectP2 = await CreateProjectAsync(ManagerClient, "Phase11 Project P2", "Phase11 Project P1 mirror");
        await RefreshAsync(Manager);
        ProjectP3 = await CreateProjectAsync(ManagerClient, "Phase11 Project P3");
        await RefreshAsync(Manager);

        await AddMemberAsync(ManagerClient, ProjectP1, Leader.Id, RbacCatalog.TeamLeader);
        await AddMemberAsync(ManagerClient, ProjectP1, EmployeeA.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP1, Colleague.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP1, Viewer.Id, RbacCatalog.Viewer);
        await AddMemberAsync(ManagerClient, ProjectP1, NoRole.Id, RbacCatalog.Employee);

        await AddMemberAsync(ManagerClient, ProjectP2, EmployeeA.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP2, EmployeeB.Id, RbacCatalog.Employee);
        await AddMemberAsync(ManagerClient, ProjectP2, P2OnlyMember.Id, RbacCatalog.Employee);

        // Membership changes bumped every target's access version; refresh their tokens before use.
        await RefreshAsync(Leader);
        await RefreshAsync(EmployeeA);
        await RefreshAsync(Colleague);
        await RefreshAsync(Viewer);
        await RefreshAsync(NoRole);
        await RefreshAsync(EmployeeB);
        await RefreshAsync(P2OnlyMember);

        var baseTime = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        VisibleTask1 = await SeedTaskAsync(ProjectP1, "Alpha visible task", Manager.Id, EmployeeA.Id, baseTime.AddMinutes(70));
        HiddenTaskAssigned1 = await SeedTaskAsync(ProjectP1, "Delta hidden task", Manager.Id, Colleague.Id, baseTime.AddMinutes(60));
        VisibleTask2 = await SeedTaskAsync(ProjectP1, "Bravo visible task", Manager.Id, EmployeeA.Id, baseTime.AddMinutes(50));
        HiddenTaskUnassigned1 = await SeedTaskAsync(ProjectP1, "Echo hidden task", Manager.Id, null, baseTime.AddMinutes(40));
        VisibleTask3 = await SeedTaskAsync(ProjectP1, "Charlie visible task", Manager.Id, EmployeeA.Id, baseTime.AddMinutes(30));
        HiddenTaskAssigned2 = await SeedTaskAsync(ProjectP1, "Foxtrot hidden task", Manager.Id, Colleague.Id, baseTime.AddMinutes(20));
        HiddenTaskUnassigned2 = await SeedTaskAsync(ProjectP1, "Golf hidden task", Manager.Id, null, baseTime.AddMinutes(10));

        AllProjectP1TaskIds =
        [
            VisibleTask1,
            HiddenTaskAssigned1,
            VisibleTask2,
            HiddenTaskUnassigned1,
            VisibleTask3,
            HiddenTaskAssigned2,
            HiddenTaskUnassigned2,
        ];
    }

    public async Task<Guid> CreateProjectAsync(HttpClient client, string name, string? description = null)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/projects",
            new { name, description });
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

    public async Task DeactivateMemberAsync(HttpClient managerClient, Guid projectId, Guid userId)
    {
        var etag = await GetMemberEtagAsync(managerClient, projectId, userId);
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/projects/{projectId}/members/{userId}");
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        using var response = await managerClient.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<Guid> SeedTaskAsync(
        Guid projectId,
        string title,
        Guid createdBy,
        Guid? assigneeId,
        DateTimeOffset createdAtUtc,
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
            createdAtUtc);
        if (status is TaskItemStatus.InProgress or TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.InProgress, createdAtUtc);
        }

        if (status == TaskItemStatus.Done)
        {
            task.ChangeStatus(TaskItemStatus.Done, createdAtUtc);
        }

        db.TaskItems.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    }

    public async Task<Guid> SeedGrantAsync(Guid userId, Guid grantedBy, string permissionCode)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var now = DateTimeOffset.UtcNow;
        var grant = UserPermission.Create(
            Guid.NewGuid(),
            userId,
            RbacApi.PermissionId(permissionCode),
            grantedBy,
            "Phase 11 test grant",
            now.AddMinutes(-5),
            now.AddHours(1));
        db.UserPermissions.Add(grant);
        await db.SaveChangesAsync();
        return grant.Id;
    }

    public async Task<string> GetTaskEtagAsync(HttpClient client, Guid projectId, Guid taskId)
    {
        using var response = await client.GetAsync($"/api/projects/{projectId}/tasks/{taskId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
    }

    public async Task<string> GetProjectEtagAsync(HttpClient client, Guid projectId)
    {
        using var response = await client.GetAsync($"/api/projects/{projectId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag?.Tag ?? throw new InvalidOperationException("Missing ETag.");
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

    public async Task<TaskSnapshot?> ReadTaskAsync(Guid taskId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.TaskItems.AsNoTracking()
            .Where(task => task.Id == taskId)
            .Select(task => new TaskSnapshot(
                task.Title,
                task.Description,
                task.Status,
                task.AssigneeId,
                task.CreatedBy,
                task.RowVersion))
            .SingleOrDefaultAsync();
    }

    public async Task<ProjectSnapshot?> ReadProjectAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Projects.AsNoTracking()
            .Where(project => project.Id == projectId)
            .Select(project => new ProjectSnapshot(
                project.Name.Value,
                project.Description,
                project.RowVersion))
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

    public async Task<IReadOnlyList<MemberRow>> ReadMembersAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId)
            .OrderBy(member => member.UserId)
            .Select(member => new MemberRow(
                member.UserId,
                member.Responsibility,
                member.IsActive,
                member.RowVersion))
            .ToListAsync();
    }

    public async Task<int> CountTasksAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.TaskItems.AsNoTracking().CountAsync(task => task.ProjectId == projectId);
    }

    public async Task<int> CountMembersAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.ProjectMembers.AsNoTracking().CountAsync(member => member.ProjectId == projectId);
    }

    public async Task<int> CountGrantsAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.UserPermissions.AsNoTracking().CountAsync(grant => grant.UserId == userId);
    }

    public async Task<IReadOnlyList<string>> ReadUserRolesAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await (
            from userRole in db.UserRoles.AsNoTracking()
            join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userRole.UserId == userId
            select role.Name!)
            .ToListAsync();
    }

    public async Task<bool> ReadUserIsActiveAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.IsActive)
            .SingleAsync();
    }

    public async Task<bool> ProjectExistsAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.Projects.AsNoTracking().AnyAsync(project => project.Id == projectId);
    }

    /// <summary>Returns the supplied project ids in the reader's order (CreatedAtUtc descending, Id ascending).</summary>
    public async Task<IReadOnlyList<Guid>> ReadProjectIdsOrderedAsync(IEnumerable<Guid> projectIds)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var ids = projectIds.ToArray();
        var rows = await db.Projects.AsNoTracking()
            .Where(project => ids.Contains(project.Id))
            .Select(project => new { project.Id, project.CreatedAtUtc })
            .ToListAsync();
        return rows
            .OrderByDescending(row => row.CreatedAtUtc)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .ToList();
    }

    /// <summary>Returns the project's member user ids in the reader's order (JoinedAtUtc descending, UserId ascending).</summary>
    public async Task<IReadOnlyList<Guid>> ReadMemberUserIdsOrderedAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var rows = await db.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId)
            .Select(member => new { member.UserId, member.JoinedAtUtc })
            .ToListAsync();
        return rows
            .OrderByDescending(row => row.JoinedAtUtc)
            .ThenBy(row => row.UserId)
            .Select(row => row.UserId)
            .ToList();
    }

    public async Task<IReadOnlyList<AuditLog>> ReadAuditForAsync(string resourceId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.AuditLogs.AsNoTracking()
            .Where(log => log.ResourceId == resourceId)
            .OrderBy(log => log.Id)
            .ToListAsync();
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
    string? Description,
    TaskItemStatus Status,
    Guid? AssigneeId,
    Guid CreatedBy,
    byte[] RowVersion);

internal sealed record ProjectSnapshot(
    string Name,
    string? Description,
    byte[] RowVersion);

internal sealed record MemberSnapshot(
    ProjectResponsibility Responsibility,
    bool IsActive,
    byte[] RowVersion);

internal sealed record MemberRow(
    Guid UserId,
    ProjectResponsibility Responsibility,
    bool IsActive,
    byte[] RowVersion);
