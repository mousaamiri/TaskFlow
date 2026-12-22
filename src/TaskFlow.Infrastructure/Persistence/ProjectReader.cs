using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class ProjectReader(TaskFlowDbContext context) : IProjectReader
{
    public Task<ProjectDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.Projects
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ProjectDto(p.Id, p.Name.Value, p.Description, p.CreatedAtUtc, p.RowVersion))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<ProjectDto>> ListAsync(
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        CancellationToken cancellationToken)
    {
        var query = context.Projects.AsNoTracking()
            .Where(project => context.ProjectMembers.Any(member =>
                member.ProjectId == project.Id
                && member.UserId == actorId
                && member.IsActive));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(project =>
                project.Name.Value.Contains(term)
                || (project.Description != null && project.Description.Contains(term)));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .ThenBy(p => p.Id)
            .Skip(offset)
            .Take(pageSize)
            .Select(p => new ProjectDto(p.Id, p.Name.Value, p.Description, p.CreatedAtUtc, p.RowVersion))
            .ToListAsync(cancellationToken);

        return new PagedResult<ProjectDto>(items, offset, pageSize, total);
    }
}
