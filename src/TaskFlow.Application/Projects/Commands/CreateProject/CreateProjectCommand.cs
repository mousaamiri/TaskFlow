using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Projects.Commands.CreateProject;

/// <summary>Creates a project from the caller-supplied editable fields.</summary>
public sealed record CreateProjectCommand(string? Name, string? Description) : ICommand<Guid>;
