using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class TaskReader(TaskFlowDbContext context) : ITaskReader
{
    public Task<TaskDto?> GetByIdAsync(Guid projectId, Guid taskId, CancellationToken cancellationToken) =>
        context.TaskItems.AsNoTracking()
            .Where(task => task.ProjectId == projectId && task.Id == taskId)
            .Select(task => new TaskDto(
                task.Id,
                task.ProjectId,
                task.Title,
                task.Description,
                task.Status,
                task.AssigneeId,
                task.CreatedBy,
                task.DueAtUtc,
                task.CreatedAtUtc,
                task.UpdatedAtUtc,
                task.ReopenedAtUtc,
                task.LastReopenReason,
                task.RowVersion))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<TaskDto>> ListAsync(
        Guid projectId,
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        TaskItemStatus? status,
        CancellationToken cancellationToken)
    {
        var query = context.TaskItems.AsNoTracking()
            .Where(task => task.ProjectId == projectId)
            .Where(task => context.ProjectMembers.Any(member =>
                member.ProjectId == projectId
                && member.UserId == actorId
                && member.IsActive
                && (member.Responsibility != ProjectResponsibility.Employee || task.AssigneeId == actorId)));

        query = ApplyFilters(query, search, status);

        var total = await query.CountAsync(cancellationToken);
        var items = await Project(query, offset, pageSize).ToListAsync(cancellationToken);

        return new PagedResult<TaskDto>(items, offset, pageSize, total);
    }

    public async Task<PagedResult<TaskDto>> ListMyTasksAsync(
        Guid actorId,
        int offset,
        int pageSize,
        string? search,
        TaskItemStatus? status,
        CancellationToken cancellationToken)
    {
        var query = context.TaskItems.AsNoTracking()
            .Where(task => task.AssigneeId == actorId
                && context.ProjectMembers.Any(member =>
                    member.ProjectId == task.ProjectId
                    && member.UserId == actorId
                    && member.IsActive));

        query = ApplyFilters(query, search, status);

        var total = await query.CountAsync(cancellationToken);
        var items = await Project(query, offset, pageSize).ToListAsync(cancellationToken);

        return new PagedResult<TaskDto>(items, offset, pageSize, total);
    }

    private static IQueryable<TaskItem> ApplyFilters(
        IQueryable<TaskItem> query,
        string? search,
        TaskItemStatus? status)
    {
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(task =>
                task.Title.Contains(term)
                || (task.Description != null && task.Description.Contains(term)));
        }

        if (status is { } statusFilter)
        {
            query = query.Where(task => task.Status == statusFilter);
        }

        return query;
    }

    private static IQueryable<TaskDto> Project(IQueryable<TaskItem> query, int offset, int pageSize) =>
        query
            .OrderByDescending(task => task.CreatedAtUtc)
            .ThenBy(task => task.Id)
            .Skip(offset)
            .Take(pageSize)
            .Select(task => new TaskDto(
                task.Id,
                task.ProjectId,
                task.Title,
                task.Description,
                task.Status,
                task.AssigneeId,
                task.CreatedBy,
                task.DueAtUtc,
                task.CreatedAtUtc,
                task.UpdatedAtUtc,
                task.ReopenedAtUtc,
                task.LastReopenReason,
                task.RowVersion));
}
