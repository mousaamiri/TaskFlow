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

    public async Task<PagedResult<ProjectDto>> ListAsync(int offset, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.Projects.AsNoTracking();

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .ThenBy(p => p.Id)
            .Skip(offset)
            .Take(pageSize)
            .Select(p => new ProjectDto(p.Id, p.Name.Value, p.Description, p.CreatedAtUtc, p.RowVersion))
            .ToListAsync(cancellationToken);

        var page = (offset / pageSize) + 1;

        return new PagedResult<ProjectDto>(items, page, pageSize, total);
    }
}
