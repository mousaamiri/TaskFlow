using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Loads persisted user claims, current role memberships, role claims and trusted generated claims
/// from Identity and the application database, then hands them to <see cref="ClaimAggregator"/>.
/// </summary>
internal sealed class UserClaimsProvider(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    TaskFlowDbContext db) : IUserClaimsProvider
{
    public async Task<UserClaims> GetApprovedClaimsAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return new UserClaims([], []);
        }

        var userClaims = await users.GetClaimsAsync(user);
        var roleNames = await users.GetRolesAsync(user);

        var roleClaims = new List<Claim>();
        foreach (var roleName in roleNames)
        {
            var role = await roles.FindByNameAsync(roleName);
            if (role is not null)
            {
                roleClaims.AddRange(await roles.GetClaimsAsync(role));
            }
        }

        var displayName = await db.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => profile.UserId == userId)
            .Select(profile => profile.DisplayName)
            .FirstOrDefaultAsync(cancellationToken);

        return ClaimAggregator.Aggregate(
            displayName,
            user.EmailConfirmed,
            roleNames,
            userClaims.Select(ToUserClaim),
            roleClaims.Select(ToUserClaim));
    }

    private static UserClaim ToUserClaim(Claim claim) => new(claim.Type, claim.Value);
}
