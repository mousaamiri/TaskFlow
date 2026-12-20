using TaskFlow.Application.Contracts;

namespace TaskFlow.API.Contracts;

public sealed record ProjectResponse(Guid Id, string Name, string? Description, DateTimeOffset CreatedAtUtc)
{
    internal static ProjectResponse From(ProjectDto project) =>
        new(project.Id, project.Name, project.Description, project.CreatedAtUtc);
}
