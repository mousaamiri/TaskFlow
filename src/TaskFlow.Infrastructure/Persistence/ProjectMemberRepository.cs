using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Infrastructure.Persistence;

internal sealed class ProjectMemberRepository(TaskFlowDbContext context) : IProjectMemberRepository
{
    public void Add(ProjectMember member) => context.ProjectMembers.Add(member);

    public Task<ProjectMember?> FindAsync(Guid projectId, Guid userId, CancellationToken cancellationToken) =>
        context.ProjectMembers.FirstOrDefaultAsync(
            member => member.ProjectId == projectId && member.UserId == userId,
            cancellationToken);

    public void SetExpectedRowVersion(ProjectMember member, byte[] rowVersion) =>
        context.Entry(member).Property(candidate => candidate.RowVersion).OriginalValue = rowVersion;

    public Task<int> CountActiveManagersAsync(Guid projectId, CancellationToken cancellationToken) =>
        context.ProjectMembers.CountAsync(
            member => member.ProjectId == projectId
                && member.IsActive
                && member.Responsibility == ProjectResponsibility.ProjectManager,
            cancellationToken);

    public Task<bool> HasOpenTasksAsync(Guid projectId, Guid userId, CancellationToken cancellationToken) =>
        context.TaskItems.AnyAsync(
            task => task.ProjectId == projectId
                && task.AssigneeId == userId
                && task.Status != TaskItemStatus.Done,
            cancellationToken);
}
