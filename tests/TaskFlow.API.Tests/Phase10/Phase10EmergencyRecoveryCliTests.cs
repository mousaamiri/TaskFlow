using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Identity;
using TaskFlow.Domain.Sessions;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests.Phase10;

/// <summary>
/// Drives the real emergency-recovery CLI as a separate operating-system process against an isolated database.
/// It proves the operator-facing contract end to end: the one-time authorization is printed exactly once, no
/// secret (authenticator key, recovery codes, password, security stamp, JWT private key or connection password)
/// leaks to stdout/stderr, and the failure paths change nothing.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class Phase10EmergencyRecoveryCliTests(TaskFlowApiFactory factory)
{
    [Fact]
    public async Task Emergency_recovery_cli_runs_as_a_full_process_and_never_leaks_secrets()
    {
        var baseConnection = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("TaskFlowTests")!;
        var builder = new SqlConnectionStringBuilder(baseConnection);
        var database = $"TaskFlow_Tests_Emergency_{Guid.NewGuid():N}";
        var keysPath = Path.Combine(Path.GetTempPath(), $"taskflow-emergency-dp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(keysPath);

        try
        {
            await CreateDatabaseAsync(builder, database);
            var isolatedConnection = new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = database }.ConnectionString;

            await using (var db = CreateContext(builder, database))
            {
                await db.Database.MigrateAsync();
                var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
                Assert.True(
                    applied.Contains("20261223115911_AddPhase10IdentityHardening", StringComparer.Ordinal),
                    $"Isolated database migrations were not applied: {string.Join(", ", applied)}");
            }

            SeedResult successTarget;
            SeedResult cancelTarget;
            SeedResult ineligibleTarget;
            await using (var host = CreateIsolatedHost(isolatedConnection, keysPath))
            {
                using (var scope = host.Services.CreateScope())
                {
                    var hostDb = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
                    Assert.Equal(database, hostDb.Database.GetDbConnection().Database);
                }

                successTarget = await SeedTargetAsync(host, RbacCatalog.SuperAdmin, twoFactor: true, withSession: true);
                cancelTarget = await SeedTargetAsync(host, RbacCatalog.SuperAdmin, twoFactor: true, withSession: false);
                ineligibleTarget = await SeedTargetAsync(host, RbacCatalog.Viewer, twoFactor: false, withSession: false);
            }

            var successSecrets = SecretsFor(successTarget, builder);
            var cancelSecrets = SecretsFor(cancelTarget, builder);
            var ineligibleSecrets = SecretsFor(ineligibleTarget, builder);

            // 1) Success path: the operator confirms and receives the one-time authorization.
            var success = await RunCliAsync(isolatedConnection, keysPath, successTarget.Email, "YES");
            Assert.Equal(0, success.ExitCode);
            Assert.True(
                success.Stdout.Contains("Emergency 2FA recovery completed", StringComparison.Ordinal),
                "The emergency recovery CLI did not report success on stdout.");
            var authorization = ExtractAuthorization(success.Stdout);
            Assert.Equal(1, CountOccurrences(success.Stdout, authorization));
            Assert.DoesNotContain(authorization, success.Stderr, StringComparison.Ordinal);
            AssertNoSecrets(success.Stdout, successSecrets);
            AssertNoSecrets(success.Stderr, successSecrets);
            Assert.Equal(string.Empty, success.Stderr.Trim());

            await using (var db = CreateContext(builder, database))
            {
                var user = await db.Users.AsNoTracking().SingleAsync(item => item.Id == successTarget.UserId);
                Assert.False(user.TwoFactorEnabled);
                Assert.Null(user.PendingAuthenticatorKey);
                Assert.Null(user.LastAcceptedTwoFactorCodeHash);
                Assert.Null(user.LastAcceptedTwoFactorCodeHashes);
                Assert.NotNull(user.TwoFactorRecoveryAuthorizationHash);
                Assert.True(RefreshTokenHasher.TryHash(authorization, out var expectedHash));
                Assert.Equal(expectedHash, user.TwoFactorRecoveryAuthorizationHash);
                Assert.True(user.AccessVersion > successTarget.AccessVersion);
                Assert.Equal(
                    0,
                    await db.UserTokens.CountAsync(token => token.UserId == user.Id
                        && token.LoginProvider == "[AspNetUserStore]"
                        && (token.Name == "AuthenticatorKey" || token.Name == "RecoveryCodes")));
                var session = await db.RefreshSessions.AsNoTracking().SingleAsync(item => item.Id == successTarget.SessionId);
                Assert.NotNull(session.RevokedAtUtc);
                Assert.False(await db.TwoFactorChallenges.AsNoTracking()
                    .AnyAsync(challenge => challenge.UserId == user.Id && challenge.ConsumedAtUtc == null));
                var audit = await db.AuditLogs.AsNoTracking()
                    .Where(log => log.ResourceId == user.Id.ToString()
                        && log.Action == AuditActions.AuthenticatorEmergencyReset
                        && log.Outcome == AuditOutcomes.Success)
                    .SingleAsync();
                Assert.StartsWith("cli:", audit.TraceId, StringComparison.Ordinal);
                Assert.DoesNotContain(authorization, audit.TraceId, StringComparison.Ordinal);
                // The CLI audit trace is a random per-run id: it must never embed the operator's user or machine name.
                Assert.Matches("^cli:[0-9a-f]{32}$", audit.TraceId);
                if (Environment.UserName.Any(character => !Uri.IsHexDigit(character)))
                {
                    Assert.DoesNotContain(Environment.UserName, audit.TraceId, StringComparison.OrdinalIgnoreCase);
                }
                if (Environment.MachineName.Any(character => !Uri.IsHexDigit(character)))
                {
                    Assert.DoesNotContain(Environment.MachineName, audit.TraceId, StringComparison.OrdinalIgnoreCase);
                }
            }

            // 2) Cancel path: an eligible target whose operator answers NO changes nothing.
            var cancel = await RunCliAsync(isolatedConnection, keysPath, cancelTarget.Email, "NO");
            Assert.Equal(1, cancel.ExitCode);
            Assert.Contains("emergency.cancelled", cancel.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain("One-time re-enrollment authorization", cancel.Stdout, StringComparison.Ordinal);
            AssertNoSecrets(cancel.Stdout, cancelSecrets);
            AssertNoSecrets(cancel.Stderr, cancelSecrets);
            await using (var db = CreateContext(builder, database))
            {
                var user = await db.Users.AsNoTracking().SingleAsync(item => item.Id == cancelTarget.UserId);
                Assert.True(user.TwoFactorEnabled);
                Assert.Null(user.TwoFactorRecoveryAuthorizationHash);
                var audits = await db.AuditLogs.AsNoTracking()
                    .Where(log => log.ResourceId == user.Id.ToString())
                    .ToListAsync();
                Assert.Contains(
                    audits,
                    log => log.Action == AuditActions.AuthenticatorEmergencyReset && log.Outcome == AuditOutcomes.Failure);
            }

            // 3) Ineligible path: a non-privileged account is refused and audited.
            var ineligible = await RunCliAsync(isolatedConnection, keysPath, ineligibleTarget.Email, null);
            Assert.Equal(1, ineligible.ExitCode);
            Assert.Contains("emergency.ineligible_target", ineligible.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain("One-time re-enrollment authorization", ineligible.Stdout, StringComparison.Ordinal);
            AssertNoSecrets(ineligible.Stdout, ineligibleSecrets);
            AssertNoSecrets(ineligible.Stderr, ineligibleSecrets);
            await using (var db = CreateContext(builder, database))
            {
                var user = await db.Users.AsNoTracking().SingleAsync(item => item.Id == ineligibleTarget.UserId);
                Assert.False(user.TwoFactorEnabled);
                Assert.Null(user.TwoFactorRecoveryAuthorizationHash);
                var audits = await db.AuditLogs.AsNoTracking()
                    .Where(log => log.ResourceId == user.Id.ToString())
                    .ToListAsync();
                Assert.Contains(
                    audits,
                    log => log.Action == AuditActions.AuthenticatorEmergencyReset && log.Outcome == AuditOutcomes.Failure);
            }
        }
        finally
        {
            await DropDatabaseAsync(builder, database);
            if (Directory.Exists(keysPath))
            {
                Directory.Delete(keysPath, recursive: true);
            }
        }
    }

    private static WebApplicationFactory<Program> CreateIsolatedHost(string connectionString, string keysPath)
    {
        var settings = JwtTestConfiguration.Settings();
        settings["ConnectionStrings:TaskFlow"] = connectionString;
        settings["SessionCleanup:Enabled"] = "false";
        settings["DataProtection:KeysPath"] = keysPath;
        settings["Database:MigrateOnStartup"] = "false";
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Database:MigrateOnStartup", "false");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
            builder.ConfigureServices(services =>
            {
                // AddInfrastructure binds the connection string eagerly, so replace the DbContext options directly
                // to guarantee this host can only ever reach the isolated database.
                services.RemoveAll(typeof(DbContextOptions<TaskFlowDbContext>));
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<TaskFlowDbContext>));
                services.AddDbContext<TaskFlowDbContext>(options => options.UseSqlServer(connectionString));
            });
        });
    }

    private static async Task<SeedResult> SeedTargetAsync(
        WebApplicationFactory<Program> host,
        string role,
        bool twoFactor,
        bool withSession)
    {
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            EmailConfirmed = true,
        };
        var created = await users.CreateAsync(user, TestUsers.Password);
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(error => error.Description)));
        var added = await users.AddToRoleAsync(user, role);
        Assert.True(added.Succeeded, string.Join(", ", added.Errors.Select(error => error.Description)));

        string? key = null;
        string[] codes = [];
        if (twoFactor)
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
            Assert.False(string.IsNullOrWhiteSpace(key));
            var enabled = await users.SetTwoFactorEnabledAsync(user, true);
            Assert.True(enabled.Succeeded);
            codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? []).ToArray();
            Assert.NotEmpty(codes);
        }

        var managed = await users.FindByIdAsync(user.Id.ToString());
        Assert.NotNull(managed);
        var sessionId = Guid.Empty;
        if (withSession)
        {
            var now = DateTimeOffset.UtcNow;
            sessionId = Guid.NewGuid();
            db.RefreshSessions.Add(RefreshSession.Create(
                sessionId, user.Id, managed!.AccessVersion, now, now.AddDays(14), twoFactorVerifiedAtLogin: twoFactor));
            db.TwoFactorChallenges.Add(TwoFactorChallenge.Create(
                Guid.NewGuid(),
                user.Id,
                TwoFactorChallenge.LoginPurpose,
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(TwoFactorChallenge.TokenHashLength),
                now,
                now.AddMinutes(5),
                TwoFactorChallenge.DefaultMaxAttempts,
                managed.AccessVersion,
                managed.SecurityStamp ?? string.Empty));
            await db.SaveChangesAsync();
        }

        return new SeedResult(
            user.Id,
            email,
            TestUsers.Password,
            key,
            codes,
            managed!.SecurityStamp,
            managed.AccessVersion,
            sessionId);
    }

    private static async Task<CliResult> RunCliAsync(
        string connectionString,
        string keysPath,
        string email,
        string? confirmation)
    {
        var apiDll = LocateApiDll();
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = Path.GetDirectoryName(apiDll)!,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(apiDll);
        startInfo.ArgumentList.Add("--emergency-recovery-2fa");
        startInfo.ArgumentList.Add(email);
        startInfo.ArgumentList.Add("--reason");
        startInfo.ArgumentList.Add("lost device");
        startInfo.Environment["ConnectionStrings__TaskFlow"] = connectionString;
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["Database__MigrateOnStartup"] = "false";
        startInfo.Environment["SessionCleanup__Enabled"] = "false";
        startInfo.Environment["DataProtection__KeysPath"] = keysPath;
        startInfo.Environment["Logging__LogLevel__Default"] = "Warning";
        startInfo.Environment["Logging__LogLevel__Microsoft"] = "Error";
        foreach (var (key, value) in JwtTestConfiguration.Settings())
        {
            if (value is null)
            {
                continue;
            }

            startInfo.Environment[key.Replace(":", "__")] =
                value.Replace("\r\n", "\n").Replace("\n", "\\n");
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (confirmation is not null)
        {
            await process.StandardInput.WriteLineAsync(confirmation);
        }

        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The emergency recovery CLI did not exit within the timeout.");
        }

        return new CliResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static string LocateApiDll()
    {
        var testBin = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var configuration = testBin.Split(Path.DirectorySeparatorChar)
            .Any(part => part.Equals("Release", StringComparison.OrdinalIgnoreCase))
            ? "Release"
            : "Debug";
        var tfm = new DirectoryInfo(testBin).Name;
        var repoRoot = Path.GetFullPath(Path.Combine(testBin, "..", "..", "..", "..", ".."));
        var candidate = Path.Combine(repoRoot, "src", "TaskFlow.API", "bin", configuration, tfm, "TaskFlow.API.dll");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var apiBin = Path.Combine(repoRoot, "src", "TaskFlow.API", "bin");
        if (Directory.Exists(apiBin))
        {
            var found = Directory.EnumerateFiles(apiBin, "TaskFlow.API.dll", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (found is not null)
            {
                return found;
            }
        }

        throw new FileNotFoundException($"Could not locate TaskFlow.API.dll. Looked for {candidate}.");
    }

    private static string ExtractAuthorization(string stdout)
    {
        var lines = stdout.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var marker = Array.FindIndex(
            lines,
            line => line.Contains("One-time re-enrollment authorization", StringComparison.Ordinal));
        Assert.True(marker >= 0, "Authorization banner was not printed to stdout.");
        var candidate = lines.Skip(marker + 1).FirstOrDefault(line => !string.IsNullOrWhiteSpace(line));
        Assert.False(string.IsNullOrWhiteSpace(candidate), "Authorization line was not printed after the banner.");
        return candidate!.Trim();
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static void AssertNoSecrets(string text, IEnumerable<string> secrets)
    {
        foreach (var secret in secrets)
        {
            if (string.IsNullOrEmpty(secret))
            {
                continue;
            }

            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }

    private static List<string> SecretsFor(SeedResult target, SqlConnectionStringBuilder builder)
    {
        var secrets = new List<string>
        {
            JwtTestConfiguration.PrivateKeyPem,
            JwtTestConfiguration.PrivateKeyPem.Replace("\r\n", "\n").Replace("\n", "\\n"),
            target.Password,
            target.SecurityStamp!,
        };
        if (!string.IsNullOrEmpty(target.AuthenticatorKey))
        {
            secrets.Add(target.AuthenticatorKey);
        }

        secrets.AddRange(target.RecoveryCodes);
        if (!string.IsNullOrEmpty(builder.Password))
        {
            secrets.Add(builder.Password);
        }

        return secrets;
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

    private sealed record SeedResult(
        Guid UserId,
        string Email,
        string Password,
        string? AuthenticatorKey,
        string[] RecoveryCodes,
        string? SecurityStamp,
        long AccessVersion,
        Guid SessionId);

    private sealed record CliResult(int ExitCode, string Stdout, string Stderr);
}
