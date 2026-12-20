using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Projects.Commands.DeleteProject;

/// <summary>Deletes a project, guarded by the row version read from the If-Match header.</summary>
public sealed record DeleteProjectCommand(Guid Id, byte[]? ExpectedRowVersion) : ICommand;
