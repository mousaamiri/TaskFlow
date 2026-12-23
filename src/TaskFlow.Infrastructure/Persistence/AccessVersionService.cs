using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Performs set-based <c>AccessVersion = AccessVersion + 1</c> updates through <c>ExecuteUpdateAsync</c>.
/// The increment runs inside the caller's active transaction, so it commits or rolls back with the access
/// change, and the SQL-side arithmetic cannot lose a concurrent increment.
/// </summary>
internal sealed class AccessVersionService(TaskFlowDbContext db) : IAccessVersionService
{
    public async Task IncrementAsync(Guid userId, CancellationToken cancellationToken)
    {
        var affected = await db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);

        if (affected != 1)
        {
            throw new InvalidOperationException(
                $"Access version increment affected {affected} user(s) for '{userId}'.");
        }
    }

    public Task IncrementRoleMembersAsync(Guid roleId, CancellationToken cancellationToken) =>
        db.Users
            .Where(user => db.UserRoles.Any(userRole => userRole.UserId == user.Id && userRole.RoleId == roleId))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);

    public Task IncrementActiveProjectMembersAsync(Guid projectId, CancellationToken cancellationToken) =>
        db.Users
            .Where(user => db.ProjectMembers.Any(member =>
                member.UserId == user.Id && member.ProjectId == projectId && member.IsActive))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.AccessVersion, user => user.AccessVersion + 1)
                    .SetProperty(user => user.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);
}
