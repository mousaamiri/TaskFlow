using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using TaskFlow.API.Contracts;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

/// <summary>
/// Concurrency, rollback, transport-security, query-cost and migration acceptance tests for Phase 09.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class RefreshSessionHardeningApiTests(TaskFlowApiFactory factory)
{
    private const string RefreshCookieName = AuthTestDriver.RefreshCookieName;
    private const string CsrfCookieName = AuthTestDriver.CsrfCookieName;

    [Fact]
    public async Task Refresh_racing_with_logout_all_cannot_produce_a_usable_session()
    {
        var gate = new PauseGate();
        using var host = CreateHostWithAccessStateGate(gate);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);

        gate.Arm();
        var refreshTask = AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var logoutAllTask = Task.Run(async () =>
        {
            using var stateless = AuthTestDriver.CreateStatelessClient(host);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout-all");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            using var response = await stateless.SendAsync(request);
            return response.StatusCode;
        });

        gate.Release.SetResult();
        var refreshResult = await refreshTask;
        var logoutStatus = await logoutAllTask;

        Assert.Equal(HttpStatusCode.NoContent, logoutStatus);
        Assert.Equal(HttpStatusCode.OK, refreshResult.Status);
        var refreshed = JsonSerializer.Deserialize<LoginResponse>(refreshResult.Json!, JsonSerializerOptions.Web)!;
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(host, refreshed.AccessToken));
        var (successorStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, refreshResult.RefreshCookie!, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.Unauthorized, successorStatus);
        Assert.NotNull((await ReadSessionAsync(sid))!.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_racing_with_role_change_is_rejected_and_rolls_back_the_rotation()
    {
        var gate = new PauseGate();
        using var host = CreateHostWithAccessStateGate(gate);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);

        gate.Arm();
        var refreshTask = AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        using (var scope = factory.Services.CreateScope())
        {
            var versions = scope.ServiceProvider.GetRequiredService<IAccessVersionService>();
            await versions.IncrementAsync(user.Id, CancellationToken.None);
        }

        gate.Release.SetResult();
        var result = await refreshTask;

        Assert.Equal(HttpStatusCode.Unauthorized, result.Status);
        var token = Assert.Single(await ReadTokensAsync(sid));
        Assert.Null(token.ConsumedAtUtc);
        Assert.Null(token.ReplacedById);
    }

    [Fact]
    public async Task Rollback_on_failure_between_consume_and_successor_insert_leaves_the_token_usable()
    {
        var interceptor = new FailOnSuccessorInsertInterceptor();
        using var host = CreateHostWithInterceptor(interceptor);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);

        interceptor.Arm();
        var (status, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.InternalServerError, status);

        var token = Assert.Single(await ReadTokensAsync(sid));
        Assert.Null(token.ConsumedAtUtc);
        Assert.Null(token.ReplacedById);
        Assert.Null((await ReadSessionAsync(sid))!.LastRotatedAtUtc);

        interceptor.Disarm();
        var (retryStatus, _, _) = await AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        Assert.Equal(HttpStatusCode.OK, retryStatus);
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task Antiforgery_missing_or_invalid_returns_the_stable_problem(string path)
    {
        using var host = AuthTestDriver.NewHost(factory);
        using var client = AuthTestDriver.CreateStatelessClient(host);

        using (var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = path.EndsWith("/login", StringComparison.Ordinal)
                ? JsonContent.Create(new { email = "nobody@example.com", password = "whatever" })
                : null,
        })
        using (var response = await client.SendAsync(request))
        {
            await AssertCsrfProblemAsync(response);
        }

        var (csrfToken, csrfCookie) = await AuthTestDriver.GetCsrfAsync(client);
        using (var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = path.EndsWith("/login", StringComparison.Ordinal)
                ? JsonContent.Create(new { email = "nobody@example.com", password = "whatever" })
                : null,
        })
        {
            request.Headers.Add("Cookie", $"{CsrfCookieName}={csrfCookie}");
            request.Headers.Add("X-CSRF-TOKEN", csrfToken + "-tampered");
            using var response = await client.SendAsync(request);
            await AssertCsrfProblemAsync(response);
        }
    }

    [Fact]
    public async Task Cors_allows_only_the_configured_origin_with_credentials()
    {
        using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Cors:AllowedOrigins:0", "https://app.example.com"));
        using var client = AuthTestDriver.CreateStatelessClient(host);

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf"))
        {
            request.Headers.Add("Origin", "https://app.example.com");
            using var response = await client.SendAsync(request);
            Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowed));
            Assert.Equal("https://app.example.com", allowed.Single());
            Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var credentials));
            Assert.Equal("true", credentials.Single());
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf"))
        {
            request.Headers.Add("Origin", "https://evil.example");
            using var response = await client.SendAsync(request);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    public async Task Auth_responses_are_no_store()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var (csrfToken, _) = await AuthTestDriver.GetCsrfAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = user.Email, password = TestUsers.Password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var secondClient = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(secondClient, user);
        using var stateless = AuthTestDriver.CreateStatelessClient(host);
        using var refreshRequest = AuthTestDriver.RefreshRequest(login.RefreshToken, login.CsrfCookie, login.CsrfToken);
        using var refreshResponse = await stateless.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        Assert.True(refreshResponse.Headers.CacheControl?.NoStore);
        var refreshedCookie = AuthTestDriver.ExtractCookie(refreshResponse, AuthTestDriver.RefreshCookieName);
        Assert.False(string.IsNullOrEmpty(refreshedCookie));

        using var logoutRequest = AuthTestDriver.LogoutRequest(refreshedCookie!, login.CsrfCookie, login.CsrfToken);
        using var logoutResponse = await stateless.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        Assert.True(logoutResponse.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Database_failure_during_refresh_returns_500_without_revoking_or_issuing()
    {
        var interceptor = new FailOnRefreshTokenQueryInterceptor();
        using var host = CreateHostWithInterceptor(interceptor);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);
        var sid = SidOf(login.AccessToken);

        interceptor.Arm();
        var (status, cookie, _) = await AuthTestDriver.SendRefreshAsync(
            host, login.RefreshToken, login.CsrfCookie, login.CsrfToken);

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Null(cookie);
        Assert.Null((await ReadSessionAsync(sid))!.RevokedAtUtc);
        Assert.Null(Assert.Single(await ReadTokensAsync(sid)).ConsumedAtUtc);
    }

    [Fact]
    public async Task Protected_request_uses_a_single_session_state_query()
    {
        var counter = new CountingCommandInterceptor();
        using var host = CreateHostWithInterceptor(counter);
        var user = await TestUsers.CreateAsync(factory);
        using var client = AuthTestDriver.CreateCookieClient(host);
        var login = await AuthTestDriver.LoginAsync(client, user);

        counter.Reset();
        Assert.Equal(HttpStatusCode.OK, await GetMeAsync(host, login.AccessToken));

        Assert.Equal(1, counter.SessionQueries);
        Assert.True(
            counter.TotalQueries <= 8,
            $"Expected a small constant query count for a protected request, saw {counter.TotalQueries}.");
    }

    [Fact]
    public async Task Migration_upgrade_from_v080_preserves_data_and_clean_install_succeeds()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var upgradeDb = $"TaskFlow_Tests_Upgrade_{Guid.NewGuid():N}";
        var cleanDb = $"TaskFlow_Tests_Clean_{Guid.NewGuid():N}";

        try
        {
            await CreateDatabaseAsync(builder, upgradeDb);
            await CreateDatabaseAsync(builder, cleanDb);

            Guid userId;
            Guid roleId;
            Guid projectId;
            await using (var db = CreateContext(builder, upgradeDb))
            {
                var migrator = db.Database.GetService<IMigrator>();
                await migrator.MigrateAsync("20261222191532_AddUserAccessVersion");

                userId = Guid.NewGuid();
                roleId = (await db.Roles.SingleAsync(role => role.NormalizedName == "VIEWER")).Id;
                var now = DateTimeOffset.UtcNow;
                // The user row is seeded with raw SQL against the v0.8 schema: the current EF model also maps
                // Phase 10 columns that do not exist yet at this migration level.
                var email = $"upgrade-{userId:N}@example.com";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [AspNetUsers]
                        ([Id], [IsActive], [CreatedAtUtc], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                         [EmailConfirmed], [SecurityStamp], [ConcurrencyStamp], [PhoneNumberConfirmed], [TwoFactorEnabled],
                         [LockoutEnabled], [AccessFailedCount], [AccessVersion])
                    VALUES
                        ({userId}, {true}, {now}, {email}, {email.ToUpperInvariant()}, {email}, {email.ToUpperInvariant()},
                         {true}, {Guid.NewGuid().ToString()}, {Guid.NewGuid().ToString()}, {false}, {false},
                         {true}, {0}, {3L})
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [AspNetUserRoles] ([UserId], [RoleId]) VALUES ({userId}, {roleId})
                    """);
                var project = Project.Create(Guid.NewGuid(), "Upgrade project", null, now);
                projectId = project.Id;
                db.Projects.Add(project);
                db.ProjectMembers.Add(ProjectMember.Create(
                    projectId, userId, ProjectResponsibility.Employee, now));
                await db.SaveChangesAsync();

                await migrator.MigrateAsync();
            }

            await using (var db = CreateContext(builder, upgradeDb))
            {
                Assert.True(await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.AccessVersion == 3));
                Assert.True(await db.Roles.AsNoTracking().AnyAsync(r => r.Id == roleId));
                Assert.True(await db.UserRoles.AsNoTracking().AnyAsync(ur => ur.UserId == userId && ur.RoleId == roleId));
                Assert.True(await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId));
                Assert.True(await db.ProjectMembers.AsNoTracking().AnyAsync(m => m.UserId == userId && m.ProjectId == projectId));
                Assert.Equal(0, await db.RefreshSessions.CountAsync());
                Assert.Equal(0, await db.RefreshTokens.CountAsync());
            }

            await using (var db = CreateContext(builder, cleanDb))
            {
                await db.Database.MigrateAsync();
                Assert.Equal(0, await db.RefreshSessions.CountAsync());
                Assert.Equal(0, await db.RefreshTokens.CountAsync());
                Assert.True(await db.Roles.AsNoTracking().AnyAsync());
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, upgradeDb);
            await DropDatabaseAsync(builder, cleanDb);
        }
    }

    private WebApplicationFactory<Program> CreateHostWithAccessStateGate(PauseGate gate) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccessStateReader>();
                services.AddScoped<IAccessStateReader>(provider =>
                    new PausingAccessStateReader(
                        new AccessStateReader(provider.GetRequiredService<TaskFlowDbContext>()),
                        gate));
            }));

    private WebApplicationFactory<Program> CreateHostWithInterceptor(IInterceptor interceptor) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                var connectionString = factory.Services
                    .GetRequiredService<IConfiguration>()
                    .GetConnectionString("TaskFlowTests")!;
                services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
                services.AddDbContext<TaskFlowDbContext>(options =>
                    options.UseSqlServer(connectionString).AddInterceptors(interceptor));
            }));

    private static Guid SidOf(string accessToken) =>
        Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(accessToken).GetClaim("sid").Value);

    private static async Task<HttpStatusCode> GetMeAsync(WebApplicationFactory<Program> host, string? accessToken)
    {
        using var client = AuthTestDriver.CreateStatelessClient(host);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task AssertCsrfProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.True(
            document.RootElement.TryGetProperty("code", out var code),
            $"Expected a 'code' property in the problem response, got: {body}");
        Assert.Equal("auth.csrf_invalid", code.GetString());
    }

    private async Task<RefreshSession?> ReadSessionAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshSessions.AsNoTracking().SingleOrDefaultAsync(session => session.Id == sessionId);
    }

    private async Task<List<RefreshToken>> ReadTokensAsync(Guid sessionId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        return await db.RefreshTokens.AsNoTracking().Where(token => token.SessionId == sessionId).ToListAsync();
    }

    private static TaskFlowDbContext CreateContext(SqlConnectionStringBuilder template, string database)
    {
        var builder = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = database };
        var options = new DbContextOptionsBuilder<TaskFlowDbContext>()
            .UseSqlServer(builder.ConnectionString)
            .Options;
        return new TaskFlowDbContext(options);
    }

    private static async Task CreateDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{database}];";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(SqlConnectionStringBuilder template, string database)
    {
        var master = new SqlConnectionStringBuilder(template.ConnectionString) { InitialCatalog = "master" };
        await using var connection = new SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID('{database}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{database}]; END;";
        await command.ExecuteNonQueryAsync();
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

    private sealed class FailOnSuccessorInsertInterceptor : SaveChangesInterceptor
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public void Disarm() => Interlocked.Exchange(ref _armed, 0);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1
                && eventData.Context!.ChangeTracker.Entries<RefreshToken>()
                    .Any(entry => entry.State == EntityState.Added))
            {
                throw new InvalidOperationException("Simulated failure while inserting the successor token.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class FailOnRefreshTokenQueryInterceptor : DbCommandInterceptor
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1
                && command.CommandText.Contains("RefreshTokens", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated database failure.");
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class CountingCommandInterceptor : DbCommandInterceptor
    {
        private int _total;
        private int _session;

        public int TotalQueries => Volatile.Read(ref _total);

        public int SessionQueries => Volatile.Read(ref _session);

        public void Reset()
        {
            Interlocked.Exchange(ref _total, 0);
            Interlocked.Exchange(ref _session, 0);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _total);
            if (command.CommandText.Contains("RefreshSessions", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _session);
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
