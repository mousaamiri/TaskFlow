using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Queries.GetProjectById;

/// <summary>Reads a single project through the read-side abstraction without tracking.</summary>
public sealed class GetProjectByIdQueryHandler(IProjectReader reader)
    : IQueryHandler<GetProjectByIdQuery, ProjectDto>
{
    public async Task<Result<ProjectDto>> Handle(GetProjectByIdQuery request, CancellationToken cancellationToken)
    {
        var project = await reader.GetByIdAsync(request.Id, cancellationToken);

        return project is null
            ? Error.NotFound("project.not_found", "Project was not found.")
            : project;
    }
}
