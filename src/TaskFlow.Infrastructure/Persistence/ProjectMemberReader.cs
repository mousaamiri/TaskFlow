using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class ProjectMemberReader(TaskFlowDbContext context) : IProjectMemberReader
{
    public async Task<PagedResult<ProjectMemberDto>> ListAsync(
        Guid projectId,
        Guid actorId,
        int offset,
        int pageSize,
        bool? isActive,
        CancellationToken cancellationToken)
    {
        var query = context.ProjectMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId)
            .Where(member => context.ProjectMembers.Any(actor =>
                actor.ProjectId == projectId
                && actor.UserId == actorId
                && actor.IsActive
                && actor.Responsibility == ProjectResponsibility.ProjectManager));
        if (isActive is { } active)
        {
            query = query.Where(member => member.IsActive == active);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(member => member.JoinedAtUtc)
            .ThenBy(member => member.UserId)
            .Skip(offset)
            .Take(pageSize)
            .Select(member => new ProjectMemberDto(
                member.ProjectId,
                member.UserId,
                member.Responsibility,
                member.IsActive,
                member.JoinedAtUtc,
                member.RowVersion))
            .ToListAsync(cancellationToken);

        return new PagedResult<ProjectMemberDto>(items, offset, pageSize, total);
    }
}
