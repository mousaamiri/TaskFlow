using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class AccessVersionConcurrencyApiTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Concurrent_increments_do_not_lose_updates()
    {
        var user = await TestUsers.CreateAsync(factory);
        var initialVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);

        await RunConcurrentlyAsync(Enumerable.Range(0, 12).Select(_ => (Func<Task>)(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var accessVersions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await accessVersions.IncrementAsync(user.Id, CancellationToken.None);
        })).ToArray());

        Assert.Equal(initialVersion + 12, await TestUsers.GetAccessVersionAsync(factory, user.Id));

        using var staleClient = factory.CreateClient();
        staleClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateValid(user.Id, initialVersion));
        using (var stale = await staleClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        }

        using var freshClient = await TestUsers.CreateMintedClientAsync(factory, user);
        using var fresh = await freshClient.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task Concurrent_role_member_increments_are_not_lost()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var users = new[]
        {
            await TestUsers.CreateAsync(factory, RbacCatalog.Employee),
            await TestUsers.CreateAsync(factory, RbacCatalog.Employee),
            await TestUsers.CreateAsync(factory, RbacCatalog.Employee),
        };
        var initialVersions = new Dictionary<Guid, long>();
        foreach (var user in users)
        {
            initialVersions[user.Id] = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        }

        var roleId = RbacApi.RoleId(RbacCatalog.Employee);
        await RunConcurrentlyAsync(Enumerable.Range(0, 5).Select(_ => (Func<Task>)(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var accessVersions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await accessVersions.IncrementRoleMembersAsync(roleId, CancellationToken.None);
        })).ToArray());

        foreach (var user in users)
        {
            Assert.Equal(initialVersions[user.Id] + 5, await TestUsers.GetAccessVersionAsync(factory, user.Id));
        }
    }

    [Fact]
    public async Task Rolled_back_transaction_does_not_keep_a_version_increment()
    {
        var user = await TestUsers.CreateAsync(factory);
        var initialVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var accessVersions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await using var transaction = await db.Database.BeginTransactionAsync();

            await accessVersions.IncrementAsync(user.Id, CancellationToken.None);
            Assert.Equal(
                initialVersion + 1,
                await db.Users.AsNoTracking()
                    .Where(candidate => candidate.Id == user.Id)
                    .Select(candidate => candidate.AccessVersion)
                    .SingleAsync());

            await transaction.RollbackAsync();
        }

        Assert.Equal(initialVersion, await TestUsers.GetAccessVersionAsync(factory, user.Id));
    }

    [Fact]
    public async Task Login_retries_when_access_version_changes_during_claim_load()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserClaimsProvider>();
                services.AddScoped<IUserClaimsProvider>(provider => new VersionBumpingClaimsProvider(
                    provider.GetRequiredService<IAccessVersionService>(),
                    user.Id));
            }));
        using var client = host.CreateClient();

        var token = await TestUsers.LoginAsync(client, user);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        Assert.Equal("2", jwt.Claims.Single(claim => claim.Type == "access_version").Value);
        Assert.Equal(2, await TestUsers.GetAccessVersionAsync(factory, user.Id));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var me = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Login_retries_when_a_real_role_change_happens_during_claim_load()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var user = await TestUsers.CreateAsync(factory, RbacCatalog.Employee);
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserClaimsProvider>();
                services.AddScoped<IUserClaimsProvider>(provider => new RoleChangingClaimsProvider(
                    new UserClaimsProvider(
                        provider.GetRequiredService<UserManager<ApplicationUser>>(),
                        provider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
                        provider.GetRequiredService<TaskFlowDbContext>()),
                    provider.GetRequiredService<IServiceScopeFactory>(),
                    user.Id,
                    RbacApi.RoleId(RbacCatalog.Viewer)));
            }));
        using var client = host.CreateClient();

        var token = await TestUsers.LoginAsync(client, user);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        Assert.Equal("2", jwt.Claims.Single(claim => claim.Type == CustomClaimTypes.AccessVersion).Value);
        Assert.Equal(2, await TestUsers.GetAccessVersionAsync(factory, user.Id));
        Assert.Contains(jwt.Claims, claim =>
            claim.Type == CustomClaimTypes.Role && claim.Value == RbacCatalog.Employee);
        Assert.Contains(jwt.Claims, claim =>
            claim.Type == CustomClaimTypes.Role && claim.Value == RbacCatalog.Viewer);
    }

    [Fact]
    public async Task Concurrent_role_assignments_on_the_same_user_never_lose_or_duplicate_increments()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var user = await TestUsers.CreateAsync(factory);
        var initialVersion = await TestUsers.GetAccessVersionAsync(factory, user.Id);

        async Task<Result> AssignAsync(string roleName)
        {
            using var scope = factory.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IRbacStore>();
            return await store.AssignRoleAsync(user.Id, RbacApi.RoleId(roleName), CancellationToken.None);
        }

        var results = await RunConcurrentlyAsync(
            () => AssignAsync(RbacCatalog.Employee),
            () => AssignAsync(RbacCatalog.Viewer));

        var successCount = results.Count(result => result.IsSuccess);
        Assert.InRange(successCount, 1, 2);
        Assert.All(
            results.Where(result => !result.IsSuccess),
            result => Assert.Equal("role.assign_failed", result.Error!.Code));
        Assert.Equal(initialVersion + successCount, await TestUsers.GetAccessVersionAsync(factory, user.Id));

        using var verifyScope = factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var assignedRoles = await db.UserRoles.CountAsync(userRole => userRole.UserId == user.Id);
        Assert.Equal(successCount, assignedRoles);
    }

    [Fact]
    public async Task Concurrent_role_permission_changes_bump_all_members_without_losing_increments()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var members = new[]
        {
            await TestUsers.CreateAsync(factory, RbacCatalog.Employee),
            await TestUsers.CreateAsync(factory, RbacCatalog.Employee),
        };
        var unrelated = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        var initialVersions = new Dictionary<Guid, long>();
        foreach (var user in members.Append(unrelated))
        {
            initialVersions[user.Id] = await TestUsers.GetAccessVersionAsync(factory, user.Id);
        }

        var roleId = RbacApi.RoleId(RbacCatalog.Employee);
        async Task<Result> AddPermissionAsync(string permissionCode)
        {
            using var scope = factory.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IRbacStore>();
            return await store.AddRolePermissionAsync(
                roleId,
                RbacApi.PermissionId(permissionCode),
                CancellationToken.None);
        }

        var results = await RunConcurrentlyAsync(
            () => AddPermissionAsync(PermissionCodes.ProjectsCreate),
            () => AddPermissionAsync(PermissionCodes.ProjectsDelete));

        Assert.All(results, result => Assert.True(result.IsSuccess));
        foreach (var member in members)
        {
            Assert.Equal(initialVersions[member.Id] + 2, await TestUsers.GetAccessVersionAsync(factory, member.Id));
        }

        Assert.Equal(initialVersions[unrelated.Id], await TestUsers.GetAccessVersionAsync(factory, unrelated.Id));
    }

    [Fact]
    public async Task Concurrent_duplicate_role_permission_removals_return_one_success_and_one_not_found()
    {
        await using var rbac = await RbacScope.CreateAsync(factory);
        var roleId = RbacApi.RoleId(RbacCatalog.Employee);
        var permissionId = RbacApi.PermissionId(PermissionCodes.ProjectsRead);
        var member = await TestUsers.CreateAsync(factory, RbacCatalog.Employee);
        var unrelated = await TestUsers.CreateAsync(factory, RbacCatalog.Viewer);
        var memberVersion = await TestUsers.GetAccessVersionAsync(factory, member.Id);
        var unrelatedVersion = await TestUsers.GetAccessVersionAsync(factory, unrelated.Id);

        async Task<Result> RemoveAsync()
        {
            using var scope = factory.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IRbacStore>();
            return await store.RemoveRolePermissionAsync(roleId, permissionId, CancellationToken.None);
        }

        var results = await RunConcurrentlyAsync(RemoveAsync, RemoveAsync);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        var failure = results.Single(result => !result.IsSuccess);
        Assert.Equal("role_permission.not_found", failure.Error!.Code);
        Assert.Equal(memberVersion + 1, await TestUsers.GetAccessVersionAsync(factory, member.Id));
        Assert.Equal(unrelatedVersion, await TestUsers.GetAccessVersionAsync(factory, unrelated.Id));
    }

    [Fact]
    public async Task Concurrent_membership_additions_serialize_and_bump_once()
    {
        using var host = RbacTestHost.Create(factory, new TestPrivilegedAssurance());
        var manager = await RbacApi.CreateUserAsync(factory, RbacCatalog.ProjectManager);
        var target = await RbacApi.CreateUserAsync(factory);
        using var managerClient = await TestUsers.CreateMintedClientAsync(host, manager);

        Guid projectId;
        using (var create = await managerClient.PostAsJsonAsync(
            "/api/projects",
            new { name = "Concurrent membership", description = (string?)null }))
        {
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            projectId = (await RbacApi.JsonAsync(create)).GetProperty("id").GetGuid();
        }

        var initialVersion = await TestUsers.GetAccessVersionAsync(factory, target.Id);

        async Task<HttpResponseMessage> AddAsync()
        {
            var client = await TestUsers.CreateMintedClientAsync(host, manager);
            return await client.PostAsJsonAsync(
                $"/api/projects/{projectId}/members",
                new { userId = target.Id, responsibility = RbacCatalog.Employee });
        }

        var responses = await RunConcurrentlyAsync(AddAsync, AddAsync);
        try
        {
            var statuses = responses.Select(response => response.StatusCode).ToArray();
            Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.Created));
            Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        Assert.Equal(initialVersion + 1, await TestUsers.GetAccessVersionAsync(factory, target.Id));
    }

    [Fact]
    public async Task In_flight_request_validated_before_access_change_completes_but_next_request_is_rejected()
    {
        var gate = new PauseGate();
        var assurance = new TestPrivilegedAssurance();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPrivilegedAssurance>();
                services.AddSingleton<IPrivilegedAssurance>(assurance);
                services.RemoveAll<IAccessStateReader>();
                services.AddSingleton(gate);
                services.AddScoped<IAccessStateReader>(provider => new PausingAccessStateReader(
                    new AccessStateReader(provider.GetRequiredService<TaskFlowDbContext>()),
                    gate));
            }));

        var admin = await RbacApi.CreateUserAsync(factory, "Admin");
        var target = await RbacApi.CreateUserAsync(factory, RbacCatalog.Employee);
        using var adminClient = await TestUsers.CreateMintedClientAsync(host, admin);
        using var targetClient = await TestUsers.CreateMintedClientAsync(host, target);

        gate.Arm();
        var inFlight = targetClient.GetAsync("/api/projects");
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        using (var assign = await adminClient.PutAsync(
            $"/api/admin/users/{target.Id}/roles/{RbacApi.RoleId(RbacCatalog.Viewer)}",
            content: null))
        {
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
        }

        gate.Release.TrySetResult();
        using (var completed = await inFlight)
        {
            // Admission-time freshness was validated before the change, so the in-flight request still runs.
            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        }

        using (var next = await targetClient.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, next.StatusCode);
        }
    }

    [Fact]
    public async Task Stale_user_manager_save_cannot_overwrite_access_version_or_is_active()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var staleScope = factory.Services.CreateScope();
        var staleUsers = staleScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var staleUser = await staleUsers.FindByIdAsync(user.Id.ToString());
        Assert.NotNull(staleUser);
        var originalVersion = staleUser!.AccessVersion;

        using (var changeScope = factory.Services.CreateScope())
        {
            var status = changeScope.ServiceProvider.GetRequiredService<IAccountStatusService>();
            Assert.True((await status.SetActiveAsync(user.Id, false, CancellationToken.None)).IsSuccess);
        }

        staleUser.IsActive = true;
        staleUser.AccessVersion = originalVersion;
        var update = await staleUsers.UpdateAsync(staleUser);

        Assert.False(update.Succeeded);
        Assert.Contains(update.Errors, error => error.Code == "ConcurrencyFailure");

        using var verifyScope = factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var persisted = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == user.Id);
        Assert.False(persisted.IsActive);
        Assert.Equal(originalVersion + 1, persisted.AccessVersion);
    }

    [Fact]
    public async Task Stale_user_manager_save_cannot_overwrite_a_direct_access_version_increment()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var staleScope = factory.Services.CreateScope();
        var staleUsers = staleScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var staleUser = await staleUsers.FindByIdAsync(user.Id.ToString());
        Assert.NotNull(staleUser);
        var originalVersion = staleUser!.AccessVersion;

        using (var changeScope = factory.Services.CreateScope())
        {
            var versions = changeScope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await versions.IncrementAsync(user.Id, CancellationToken.None);
        }

        staleUser.AccessVersion = originalVersion;
        var update = await staleUsers.UpdateAsync(staleUser);

        Assert.False(update.Succeeded);
        Assert.Contains(update.Errors, error => error.Code == "ConcurrencyFailure");

        using var verifyScope = factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var persisted = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == user.Id);
        Assert.Equal(originalVersion + 1, persisted.AccessVersion);
    }

    [Fact]
    public async Task Password_reset_during_login_prevents_old_password_token_issuance()
    {
        var user = await TestUsers.CreateAsync(factory);
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPasswordHasher<ApplicationUser>>();
                services.AddScoped<IPasswordHasher<ApplicationUser>>(provider =>
                    new ResettingPasswordHasher(provider.GetRequiredService<IServiceScopeFactory>()));
            }));
        using var client = host.CreateClient();

        using var csrfResponse = await client.GetAsync("/api/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<TaskFlow.API.Contracts.CsrfTokenResponse>();
        Assert.NotNull(csrf);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrf.CsrfToken);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private sealed class PauseGate
    {
        private int _armed;

        public TaskCompletionSource Entered { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm()
        {
            Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _armed, 1);
        }

        public async Task WaitIfArmedAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 0)
            {
                return;
            }

            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    private static async Task RunConcurrentlyAsync(params Func<Task>[] operations)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = operations.Select(async operation =>
        {
            await start.Task;
            await operation();
        }).ToArray();
        start.SetResult();
        await Task.WhenAll(tasks);
    }

    private static async Task<T[]> RunConcurrentlyAsync<T>(params Func<Task<T>>[] operations)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = operations.Select(async operation =>
        {
            await start.Task;
            return await operation();
        }).ToArray();
        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    private sealed class PausingAccessStateReader(IAccessStateReader inner, PauseGate gate) : IAccessStateReader
    {
        public async Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken)
        {
            var state = await inner.GetAsync(userId, cancellationToken);
            await gate.WaitIfArmedAsync(cancellationToken);
            return state;
        }

        public async Task<UserSessionAccessState?> GetWithSessionAsync(
            Guid userId,
            Guid sessionId,
            CancellationToken cancellationToken)
        {
            var state = await inner.GetWithSessionAsync(userId, sessionId, cancellationToken);
            await gate.WaitIfArmedAsync(cancellationToken);
            return state;
        }
    }

    private sealed class ResettingPasswordHasher(IServiceScopeFactory scopeFactory) : IPasswordHasher<ApplicationUser>
    {
        private readonly PasswordHasher<ApplicationUser> _inner = new();
        private int _calls;

        public string HashPassword(ApplicationUser user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(
            ApplicationUser user,
            string hashedPassword,
            string providedPassword)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                using var scope = scopeFactory.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var account = scope.ServiceProvider.GetRequiredService<IAccountService>();
                var target = users.FindByIdAsync(user.Id.ToString()).GetAwaiter().GetResult()
                    ?? throw new InvalidOperationException("User not found.");
                var token = users.GeneratePasswordResetTokenAsync(target).GetAwaiter().GetResult();
                var reset = account.ResetAsync(
                    new ResetPassword
                    {
                        Email = target.Email!,
                        Token = token,
                        NewPassword = "Test-Reset-Password9!",
                    },
                    CancellationToken.None).GetAwaiter().GetResult();
                Assert.True(reset.IsSuccess);
            }

            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    private sealed class VersionBumpingClaimsProvider(
        IAccessVersionService accessVersions,
        Guid targetUserId) : IUserClaimsProvider
    {
        private int _calls;

        public async Task<UserClaims> GetApprovedClaimsAsync(
            Guid userId,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                await accessVersions.IncrementAsync(targetUserId, cancellationToken);
            }

            return new UserClaims([RbacCatalog.Employee], []);
        }
    }

    private sealed class RoleChangingClaimsProvider(
        UserClaimsProvider inner,
        IServiceScopeFactory scopeFactory,
        Guid targetUserId,
        Guid roleId) : IUserClaimsProvider
    {
        private int _calls;

        public async Task<UserClaims> GetApprovedClaimsAsync(
            Guid userId,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                using var scope = scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IRbacStore>();
                var assigned = await store.AssignRoleAsync(targetUserId, roleId, cancellationToken);
                Assert.True(assigned.IsSuccess);
            }

            return await inner.GetApprovedClaimsAsync(userId, cancellationToken);
        }
    }
}
