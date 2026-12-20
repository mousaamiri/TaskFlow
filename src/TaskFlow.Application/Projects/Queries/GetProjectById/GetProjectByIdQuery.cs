using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Projects.Queries.GetProjectById;

/// <summary>Reads one project and returns a DTO; it never returns a tracked entity.</summary>
public sealed record GetProjectByIdQuery(Guid Id) : IQuery<ProjectDto>;
