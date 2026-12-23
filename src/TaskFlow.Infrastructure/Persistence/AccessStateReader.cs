using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class AccessStateReader(TaskFlowDbContext db) : IAccessStateReader
{
    public async Task<UserAccessState?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserAccessState(user.Id, user.AccessVersion, user.IsActive, user.EmailConfirmed))
            .SingleOrDefaultAsync(cancellationToken);
}
