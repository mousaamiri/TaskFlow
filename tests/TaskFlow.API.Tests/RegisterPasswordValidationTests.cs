using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Common;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

/// <summary>
/// Registration must validate the password exactly once. <see cref="UserManager{TUser}.CreateAsync"/> already runs
/// every registered <see cref="IPasswordValidator{TUser}"/>, so a second pass in the account service would double
/// the work and the failure surface of every registration.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class RegisterPasswordValidationTests(TaskFlowApiFactory factory)
{
    private const string ValidPassword = "Valid-Password-1!";
    private const string WeakPassword = "short";

    [Fact]
    public async Task Registration_validates_the_password_exactly_once()
    {
        var counter = new CountingPasswordValidator();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddSingleton<IPasswordValidator<ApplicationUser>>(counter)));
        var email = $"{Guid.NewGuid():N}@example.com";

        using (var scope = host.Services.CreateScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var result = await accounts.RegisterAsync(
                new Register { Email = email, Password = ValidPassword, DisplayName = "Sam" },
                CancellationToken.None);
            Assert.True(result.IsSuccess);
        }

        Assert.Equal(1, counter.Calls);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            Assert.Equal(1, await db.Users.CountAsync(user => user.Email == email));
        }
    }

    [Fact]
    public async Task A_weak_password_is_rejected_without_leaving_an_account_behind()
    {
        using var host = AuthTestDriver.NewHost(factory);
        var email = $"{Guid.NewGuid():N}@example.com";
        int usersBefore;
        int profilesBefore;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            usersBefore = await db.Users.CountAsync();
            profilesBefore = await db.Set<UserProfile>().CountAsync();
        }

        using (var scope = host.Services.CreateScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var result = await accounts.RegisterAsync(
                new Register { Email = email, Password = WeakPassword, DisplayName = "Sam" },
                CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorType.Validation, result.Error!.Type);
            Assert.Equal("auth.invalid", result.Error.Code);
        }

        // A fresh context proves the failure inside the transaction rolled back without an account or profile row.
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            Assert.False(await db.Users.AnyAsync(user => user.Email == email));
            Assert.Equal(usersBefore, await db.Users.CountAsync());
            Assert.Equal(profilesBefore, await db.Set<UserProfile>().CountAsync());
        }

        using (var scope = host.Services.CreateScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
            var result = await accounts.RegisterAsync(
                new Register { Email = email, Password = ValidPassword, DisplayName = "Sam" },
                CancellationToken.None);
            Assert.True(result.IsSuccess);
        }

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Email == email);
            Assert.True(await db.Set<UserProfile>().AnyAsync(profile => profile.UserId == user.Id));
        }
    }

    private sealed class CountingPasswordValidator : IPasswordValidator<ApplicationUser>
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<IdentityResult> ValidateAsync(
            UserManager<ApplicationUser> manager,
            ApplicationUser user,
            string? password)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(IdentityResult.Success);
        }
    }
}
