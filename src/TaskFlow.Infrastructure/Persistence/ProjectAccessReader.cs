using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class ProjectAccessReader(TaskFlowDbContext context) : IProjectAccessReader
{
    public Task<ProjectMembershipInfo?> FindMembershipAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken) =>
        context.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId && member.UserId == userId)
            .Select(member => new ProjectMembershipInfo(
                member.ProjectId,
                member.UserId,
                member.Responsibility,
                member.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
}
