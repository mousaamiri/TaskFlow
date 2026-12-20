namespace TaskFlow.API.Contracts;

/// <summary>HTTP input for creating a project. Only editable fields are accepted.</summary>
public sealed record CreateProjectRequest(string? Name, string? Description);

/// <summary>HTTP input for replacing a project's editable fields.</summary>
public sealed record UpdateProjectRequest(string? Name, string? Description);

/// <summary>HTTP response returned when a project is created.</summary>
public sealed record CreatedProjectResponse(Guid Id);
