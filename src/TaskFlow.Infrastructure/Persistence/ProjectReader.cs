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
            // Project.Name is a value object mapped through a value converter, so EF Core cannot translate a
            // string method on it. Resolve the name matches in SQL (parameterized, CHARINDEX) and keep the
            // membership scope, ordering, paging and totalCount in LINQ. The SQL also restricts to the actor's
            // active memberships so a broad term never materializes ids outside the caller's scope.
            var nameMatches = await context.Database
                .SqlQuery<Guid>($@"
                    SELECT [p].[Id] AS [Value]
                    FROM [Projects] AS [p]
                    WHERE CHARINDEX({term}, [p].[Name]) > 0
                      AND EXISTS (
                          SELECT 1
                          FROM [ProjectMembers] AS [m]
                          WHERE [m].[ProjectId] = [p].[Id]
                            AND [m].[UserId] = {actorId}
                            AND [m].[IsActive] = 1)")
                .ToListAsync(cancellationToken);

            query = query.Where(project =>
                nameMatches.Contains(project.Id)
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
